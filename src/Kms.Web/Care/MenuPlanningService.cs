using System.Globalization;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Care;

public sealed class MenuPlanningService(KmsDbContext db, CareScope scope, NutritionService nutrition)
{
    public const string RangeStatusInRange = "InRange";
    public const string RangeStatusBelowMin = "BelowMin";
    public const string RangeStatusAboveMax = "AboveMax";

    public const string AllergenCheckVerified = "Verified";
    public const string AllergenCheckNeedsReview = AllergenCatalog.StatusNeedsReview;

    public const string AuditActionMenuCreate = "care.menu.create";
    public const string AuditActionMenuPublish = "care.menu.publish";
    public const string AuditActionMenuUnpublish = "care.menu.unpublish";
    public const string AuditActionPortionCreate = "care.menu.portion.create";
    public const string AuditActionPortionUpdate = "care.menu.portion.update";
    public const string AuditActionPortionDelete = "care.menu.portion.delete";

    private const decimal MaxGramsPerChild = 10_000m;

    /// <summary>
    /// Danh sách thực đơn tuần trong phạm vi quyền của actor:
    /// - NV y tế/dinh dưỡng & BGH: toàn bộ thực đơn (Nháp + Đã công bố) của mọi khối.
    /// - Giáo viên: thực đơn ĐÃ CÔNG BỐ của khối thuộc lớp đang phụ trách.
    /// - Phụ huynh: thực đơn ĐÃ CÔNG BỐ của khối con mình đang học.
    /// </summary>
    public async Task<IReadOnlyList<WeeklyMenuListItem>> ListWeeklyMenusAsync(
        long actor, long? ageGroupId = null, DateOnly? weekStartsOn = null, CancellationToken ct = default)
    {
        var readScope = await ResolveMenuReadScopeAsync(actor, ct);
        if (!readScope.HasFullAccess && readScope.AllowedAgeGroupIds.Count == 0)
            return [];

        if (ageGroupId.HasValue && !readScope.HasFullAccess && !readScope.AllowedAgeGroupIds.Contains(ageGroupId.Value))
            throw new CareFailure(403, "Bạn không có quyền xem thực đơn của khối tuổi này.");

        var query = from m in db.WeeklyMenus.AsNoTracking()
                    join ag in db.AgeGroups.AsNoTracking() on m.AgeGroupId equals ag.Id
                    join u in db.Users.AsNoTracking() on m.CreatedById equals u.Id
                    select new { m, ag, CreatedByName = u.DisplayName };

        if (!readScope.HasFullAccess)
        {
            query = query.Where(x =>
                x.m.PublishedAtUtc != null
                && readScope.AllowedAgeGroupIds.Contains(x.m.AgeGroupId));
        }

        if (ageGroupId.HasValue)
            query = query.Where(x => x.m.AgeGroupId == ageGroupId.Value);
        if (weekStartsOn.HasValue)
            query = query.Where(x => x.m.WeekStartsOn == weekStartsOn.Value);

        var rows = await query
            .OrderByDescending(x => x.m.WeekStartsOn)
            .ThenBy(x => x.ag.MinimumCompletedMonths)
            .ThenBy(x => x.ag.Code)
            .Take(100)
            .ToListAsync(ct);

        if (rows.Count == 0)
            return [];

        var menuIds = rows.Select(x => x.m.Id).ToList();
        var portionStats = (await db.MenuPortions.AsNoTracking()
            .Where(x => menuIds.Contains(x.WeeklyMenuId))
            .GroupBy(x => x.WeeklyMenuId)
            .Select(g => new
            {
                WeeklyMenuId = g.Key,
                PortionCount = g.Count(),
                DaysPlannedCount = g.Select(p => p.ServesOn).Distinct().Count()
            })
            .ToListAsync(ct))
            .ToDictionary(x => x.WeeklyMenuId);

        return rows.Select(x =>
        {
            portionStats.TryGetValue(x.m.Id, out var stat);
            return new WeeklyMenuListItem(
                Id: x.m.Id,
                AgeGroupId: x.m.AgeGroupId,
                AgeGroupCode: x.ag.Code,
                AgeGroupName: x.ag.Name,
                WeekStartsOn: x.m.WeekStartsOn,
                WeekEndsOn: x.m.WeekStartsOn.AddDays(6),
                IsPublished: x.m.PublishedAtUtc.HasValue,
                PublishedAtUtc: x.m.PublishedAtUtc,
                CreatedByName: x.CreatedByName,
                PortionCount: stat?.PortionCount ?? 0,
                DaysPlannedCount: stat?.DaysPlannedCount ?? 0,
                SubmittedAtUtc: x.m.SubmittedAtUtc);
        }).ToList();
    }

    public async Task<WeeklyMenuDetail> CreateWeeklyMenuAsync(
        long actor, long ageGroupId, DateOnly weekStartsOn, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        if (weekStartsOn == default || weekStartsOn.Year is < 2000 or > 2100)
            throw new CareFailure(400, "Ngày bắt đầu tuần thực đơn không hợp lệ.");
        if (weekStartsOn.DayOfWeek != DayOfWeek.Monday)
            throw new CareFailure(400, "Ngày bắt đầu tuần thực đơn (WeekStartsOn) phải là Thứ 2.");

        var now = scope.UtcNow;
        long createdId;

        await using (var tx = await scope.LockAgeGroup(ageGroupId, ct))
        {
            var group = await db.AgeGroups.AsNoTracking().SingleAsync(x => x.Id == ageGroupId, ct);
            var exists = await db.WeeklyMenus.AsNoTracking()
                .AnyAsync(x => x.AgeGroupId == ageGroupId && x.WeekStartsOn == weekStartsOn, ct);
            if (exists)
                throw new CareFailure(409, $"Khối \"{group.Name}\" đã có thực đơn cho tuần bắt đầu ngày {weekStartsOn:dd/MM/yyyy}.");

            var menu = new WeeklyMenu
            {
                AgeGroupId = ageGroupId,
                WeekStartsOn = weekStartsOn,
                CreatedById = actor,
                PublishedAtUtc = null
            };
            db.WeeklyMenus.Add(menu);
            await db.SaveChangesAsync(ct);
            createdId = menu.Id;

            scope.Audit(actor, AuditActionMenuCreate, "WeeklyMenu",
                menu.Id.ToString(CultureInfo.InvariantCulture), "Draft", now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return await GetWeeklyMenuDetailAsync(actor, createdId, ct);
    }

    public async Task<WeeklyMenuDetail> AddPortionAsync(
        long actor,
        long weeklyMenuId,
        DateOnly servesOn,
        MealSlot slot,
        string? dishName,
        IReadOnlyList<PortionIngredientInput> ingredients,
        CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        var cleanDish = CareScope.Text(dishName, 120, "Tên món ăn");
        if (!Enum.IsDefined(slot))
            throw new CareFailure(400, "Bữa ăn không hợp lệ (Breakfast, Lunch, AfternoonSnack).");
        var normalizedItems = NormalizePortionIngredients(ingredients);

        var now = scope.UtcNow;

        await using (var tx = await scope.LockWeeklyMenu(weeklyMenuId, ct))
        {
            var menu = await db.WeeklyMenus.AsNoTracking().SingleAsync(x => x.Id == weeklyMenuId, ct);
            RequireDraft(menu);
            ValidateServesOnInWeek(servesOn, menu.WeekStartsOn);
            await EnsureIngredientsExistAsync(normalizedItems, ct);

            var portion = new MenuPortion
            {
                WeeklyMenuId = weeklyMenuId,
                ServesOn = servesOn,
                Slot = slot,
                DishName = cleanDish
            };
            db.MenuPortions.Add(portion);
            await db.SaveChangesAsync(ct);

            db.MenuPortionIngredients.AddRange(normalizedItems.Select(x => new MenuPortionIngredient
            {
                MenuPortionId = portion.Id,
                IngredientId = x.IngredientId,
                GramsPerChild = x.GramsPerChild
            }));

            scope.Audit(actor, AuditActionPortionCreate, "MenuPortion",
                $"{weeklyMenuId}:{portion.Id}", "Succeeded", now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return await GetWeeklyMenuDetailAsync(actor, weeklyMenuId, ct);
    }

    public async Task<WeeklyMenuDetail> UpdatePortionAsync(
        long actor,
        long portionId,
        DateOnly servesOn,
        MealSlot slot,
        string? dishName,
        IReadOnlyList<PortionIngredientInput> ingredients,
        CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        var cleanDish = CareScope.Text(dishName, 120, "Tên món ăn");
        if (!Enum.IsDefined(slot))
            throw new CareFailure(400, "Bữa ăn không hợp lệ (Breakfast, Lunch, AfternoonSnack).");
        var normalizedItems = NormalizePortionIngredients(ingredients);

        var existingInfo = await db.MenuPortions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == portionId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy món ăn trong thực đơn.");

        var now = scope.UtcNow;
        var weeklyMenuId = existingInfo.WeeklyMenuId;

        await using (var tx = await scope.LockWeeklyMenu(weeklyMenuId, ct))
        {
            var menu = await db.WeeklyMenus.AsNoTracking().SingleAsync(x => x.Id == weeklyMenuId, ct);
            RequireDraft(menu);
            ValidateServesOnInWeek(servesOn, menu.WeekStartsOn);
            await EnsureIngredientsExistAsync(normalizedItems, ct);

            var portion = await db.MenuPortions.SingleAsync(x => x.Id == portionId, ct);
            portion.ServesOn = servesOn;
            portion.Slot = slot;
            portion.DishName = cleanDish;

            db.MenuStudentSubstitutions.RemoveRange(await db.MenuStudentSubstitutions
                .Where(x => x.MenuPortionId == portionId).ToListAsync(ct));
            var oldLines = await db.MenuPortionIngredients
                .Where(x => x.MenuPortionId == portionId)
                .ToListAsync(ct);
            if (oldLines.Count > 0)
            {
                db.MenuPortionIngredients.RemoveRange(oldLines);
                await db.SaveChangesAsync(ct);
            }

            db.MenuPortionIngredients.AddRange(normalizedItems.Select(x => new MenuPortionIngredient
            {
                MenuPortionId = portionId,
                IngredientId = x.IngredientId,
                GramsPerChild = x.GramsPerChild
            }));

            scope.Audit(actor, AuditActionPortionUpdate, "MenuPortion",
                $"{weeklyMenuId}:{portionId}", "Succeeded", now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return await GetWeeklyMenuDetailAsync(actor, weeklyMenuId, ct);
    }

    public async Task<WeeklyMenuDetail> DeletePortionAsync(
        long actor, long portionId, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        var existingInfo = await db.MenuPortions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == portionId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy món ăn trong thực đơn.");

        var now = scope.UtcNow;
        var weeklyMenuId = existingInfo.WeeklyMenuId;

        await using (var tx = await scope.LockWeeklyMenu(weeklyMenuId, ct))
        {
            RequireDraft(await db.WeeklyMenus.AsNoTracking().SingleAsync(x => x.Id == weeklyMenuId, ct));
            var oldLines = await db.MenuPortionIngredients
                .Where(x => x.MenuPortionId == portionId)
                .ToListAsync(ct);
            if (oldLines.Count > 0)
                db.MenuPortionIngredients.RemoveRange(oldLines);

            var portion = await db.MenuPortions.SingleAsync(x => x.Id == portionId, ct);
            db.MenuPortions.Remove(portion);

            scope.Audit(actor, AuditActionPortionDelete, "MenuPortion",
                $"{weeklyMenuId}:{portionId}", "Succeeded", now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return await GetWeeklyMenuDetailAsync(actor, weeklyMenuId, ct);
    }

    private static void RequireDraft(WeeklyMenu menu)
    {
        if (menu.SubmittedAtUtc.HasValue || menu.PublishedAtUtc.HasValue)
            throw new CareFailure(409, "Thực đơn cần được trả về bản nháp trước khi chỉnh sửa.");
    }

    public async Task<WeeklyMenuDetail> SaveStudentSubstitutionAsync(
        long actor, long weeklyMenuId, long studentId, long portionId, string? dishName, CancellationToken ct)
    {
        await scope.RequireHealthStaff(actor, ct);
        var name = CareScope.Text(dishName, 120, "Món thay thế");
        await using (var tx = await scope.LockWeeklyMenu(weeklyMenuId, ct))
        {
            RequireDraft(await db.WeeklyMenus.AsNoTracking().SingleAsync(x => x.Id == weeklyMenuId, ct));
            var detail = await GetWeeklyMenuDetailAsync(actor, weeklyMenuId, ct);
            var matched = detail.AllergyWarnings.Where(w => w.StudentId == studentId)
                .SelectMany(w => w.MatchedItems).FirstOrDefault(i => i.PortionId == portionId)
                ?? throw new CareFailure(400, "Món ăn này không có cảnh báo dị ứng của học sinh đã chọn.");
            if (string.Equals(matched.DishName, name, StringComparison.OrdinalIgnoreCase))
                throw new CareFailure(400, "Món thay thế phải khác món chung.");
            var existing = await db.MenuStudentSubstitutions.FindAsync([portionId, studentId], ct);
            if (existing is null)
                db.MenuStudentSubstitutions.Add(new() { MenuPortionId = portionId, StudentId = studentId, DishName = name });
            else
                existing.DishName = name;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        return await GetWeeklyMenuDetailAsync(actor, weeklyMenuId, ct);
    }

    public async Task<WeeklyMenuDetail> SubmitForApprovalAsync(long actor, long menuId, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        await using (var tx = await scope.LockWeeklyMenu(menuId, ct))
        {
            var menu = await db.WeeklyMenus.SingleAsync(x => x.Id == menuId, ct);
            RequireDraft(menu);
            await RequireReadyForApproval(actor, menuId, ct);
            var now = scope.UtcNow;
            menu.SubmittedAtUtc = now;
            var recipients = await scope.UsersInRole(scope.ManagementRole, ct);
            await scope.NotifyAsync(recipients, $"menu-submitted:{menuId}:{now.Ticks}", "Thực đơn chờ duyệt",
                $"Dinh dưỡng đã gửi thực đơn tuần {menu.WeekStartsOn:dd/MM/yyyy}.", $"/thuc-don?menuId={menuId}", now, ct);
            scope.Audit(actor, "care.menu.submit", "WeeklyMenu", menuId.ToString(CultureInfo.InvariantCulture), "Submitted", now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        return await GetWeeklyMenuDetailAsync(actor, menuId, ct);
    }

    private async Task RequireReadyForApproval(long actor, long menuId, CancellationToken ct)
    {
        var detail = await GetWeeklyMenuDetailAsync(actor, menuId, ct);
        if (detail.DaysWithPortionsCount == 0)
            throw new CareFailure(400, "Thực đơn tuần cần có ít nhất một món ăn.");
        var substitutions = detail.Substitutions.Select(x => (x.StudentId, x.PortionId)).ToHashSet();
        if (detail.AllergyWarnings.Any(w => w.MatchedItems.Any(i => !substitutions.Contains((w.StudentId, i.PortionId)))))
            throw new CareFailure(409, "Cần ghi món thay thế cho từng học sinh có cảnh báo dị ứng.");
    }

    public async Task<WeeklyMenuDetail> SetPublishStatusAsync(
        long actor, long weeklyMenuId, bool publish, CancellationToken ct = default)
    {
        if (!await scope.IsManagement(actor, ct))
            throw new CareFailure(403, "Ban giám hiệu duyệt và công bố thực đơn.");
        var now = scope.UtcNow;

        await using (var tx = await scope.LockWeeklyMenu(weeklyMenuId, ct))
        {
            var menu = await db.WeeklyMenus.SingleAsync(x => x.Id == weeklyMenuId, ct);
            var group = await db.AgeGroups.AsNoTracking().SingleAsync(x => x.Id == menu.AgeGroupId, ct);

            if (publish)
            {
                if (!menu.SubmittedAtUtc.HasValue || menu.PublishedAtUtc.HasValue)
                    throw new CareFailure(409, "Chỉ duyệt thực đơn đang chờ duyệt.");
                await RequireReadyForApproval(actor, weeklyMenuId, ct);
                menu.PublishedAtUtc = now;
                scope.Audit(actor, AuditActionMenuPublish, "WeeklyMenu",
                    weeklyMenuId.ToString(CultureInfo.InvariantCulture), "Published", now);

                var recipients = await CollectMenuPublishRecipientsAsync(menu.AgeGroupId, scope.Today, ct);
                await scope.NotifyAsync(
                    recipients,
                    $"menu-published:{weeklyMenuId}",
                    $"Thực đơn tuần {menu.WeekStartsOn:dd/MM/yyyy} · {group.Name}",
                    $"Nhà trường đã công bố thực đơn tuần từ {menu.WeekStartsOn:dd/MM/yyyy} đến {menu.WeekStartsOn.AddDays(6):dd/MM/yyyy} cho khối {group.Name}.",
                    $"/thuc-don?menuId={weeklyMenuId}",
                    now, ct);
            }
            else
            {
                menu.PublishedAtUtc = null;
                menu.SubmittedAtUtc = null;
                scope.Audit(actor, AuditActionMenuUnpublish, "WeeklyMenu",
                    weeklyMenuId.ToString(CultureInfo.InvariantCulture), "Draft", now);
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return await GetWeeklyMenuDetailAsync(actor, weeklyMenuId, ct);
    }

    /// <summary>
    /// Chi tiết thực đơn tuần kèm:
    /// - Phân tích Kcal & P:L:G từng nguyên liệu -> món -> ngày -> trung bình tuần.
    /// - So sánh định mức dinh dưỡng của khối (InRange / BelowMin / AboveMax).
    /// - Tổng hợp nhu cầu nguyên liệu tuần vs tồn kho hiện tại (chỉ NV y tế/BGH).
    /// - Cảnh báo dị ứng lọc chặt theo phạm vi quyền ở server (NV y tế/BGH: cả khối; GV: chỉ lớp phụ trách; PH: chỉ con mình).
    /// </summary>
    public async Task<WeeklyMenuDetail> GetWeeklyMenuDetailAsync(
        long actor, long weeklyMenuId, CancellationToken ct = default)
    {
        var readScope = await ResolveMenuReadScopeAsync(actor, ct);

        var header = await (from m in db.WeeklyMenus.AsNoTracking()
                            join ag in db.AgeGroups.AsNoTracking() on m.AgeGroupId equals ag.Id
                            join u in db.Users.AsNoTracking() on m.CreatedById equals u.Id
                            where m.Id == weeklyMenuId
                            select new { Menu = m, AgeGroup = ag, CreatedByName = u.DisplayName })
            .SingleOrDefaultAsync(ct);

        if (!readScope.HasFullAccess)
        {
            // Enforce authorization strictly (403 on unauthorized age group or draft menu, no info leak).
            if (header is null
                || !header.Menu.PublishedAtUtc.HasValue
                || !readScope.AllowedAgeGroupIds.Contains(header.Menu.AgeGroupId))
                throw new CareFailure(403, "Bạn không có quyền xem thực đơn tuần này.");
        }

        if (header is null)
            throw new CareFailure(404, "Không tìm thấy thực đơn tuần.");

        var menu = header.Menu;
        var ageGroup = header.AgeGroup;
        var weekEnd = menu.WeekStartsOn.AddDays(6);

        var portions = await db.MenuPortions.AsNoTracking()
            .Where(x => x.WeeklyMenuId == weeklyMenuId)
            .OrderBy(x => x.ServesOn)
            .ThenBy(x => x.Slot)
            .ThenBy(x => x.Id)
            .ToListAsync(ct);

        var portionIds = portions.Select(x => x.Id).ToList();
        var portionLines = portionIds.Count == 0
            ? []
            : await (from mpi in db.MenuPortionIngredients.AsNoTracking()
                     join ing in db.Ingredients.AsNoTracking() on mpi.IngredientId equals ing.Id
                     where portionIds.Contains(mpi.MenuPortionId)
                     orderby ing.Name
                     select new
                     {
                         mpi.MenuPortionId,
                         mpi.IngredientId,
                         mpi.GramsPerChild,
                         Ingredient = ing
                     }).ToListAsync(ct);

        var linesByPortion = portionLines
            .GroupBy(x => x.MenuPortionId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var targetEntity = await nutrition.GetEffectiveNutritionTargetAsync(menu.AgeGroupId, menu.WeekStartsOn, ct);
        var targetSummary = targetEntity is null
            ? null
            : new NutritionTargetSummary(
                Id: targetEntity.Id,
                AgeGroupId: targetEntity.AgeGroupId,
                AgeGroupCode: ageGroup.Code,
                AgeGroupName: ageGroup.Name,
                EffectiveFrom: targetEntity.EffectiveFrom,
                MinEnergyKcal: targetEntity.MinEnergyKcal,
                MaxEnergyKcal: targetEntity.MaxEnergyKcal,
                MinProteinPercent: targetEntity.MinProteinPercent,
                MaxProteinPercent: targetEntity.MaxProteinPercent,
                MinFatPercent: targetEntity.MinFatPercent,
                MaxFatPercent: targetEntity.MaxFatPercent,
                MinCarbohydratePercent: targetEntity.MinCarbohydratePercent,
                MaxCarbohydratePercent: targetEntity.MaxCarbohydratePercent,
                IsActive: true);

        // Build daily breakdown for all 7 days of the week (Mon..Sun)
        var portionsByDate = portions
            .GroupBy(x => x.ServesOn)
            .ToDictionary(g => g.Key, g => g.ToList());

        var days = new List<DailyMenuNutrition>(7);
        decimal weekSumKcal = 0m, weekSumP = 0m, weekSumF = 0m, weekSumC = 0m;
        int daysWithPortions = 0;

        for (var offset = 0; offset < 7; offset++)
        {
            var date = menu.WeekStartsOn.AddDays(offset);
            var dayPortionEntities = portionsByDate.TryGetValue(date, out var list) ? list : [];

            decimal dayKcal = 0m, dayP = 0m, dayF = 0m, dayC = 0m;
            var portionDetails = new List<MenuPortionDetail>(dayPortionEntities.Count);

            foreach (var p in dayPortionEntities)
            {
                var pLines = linesByPortion.TryGetValue(p.Id, out var pl) ? pl : [];
                decimal pKcal = 0m, pP = 0m, pF = 0m, pC = 0m;
                var ingDetails = new List<PortionIngredientDetail>(pLines.Count);

                foreach (var line in pLines)
                {
                    var factor = line.GramsPerChild / 100m;
                    var kcalRaw = line.Ingredient.EnergyKcalPer100G * factor;
                    var pRaw = line.Ingredient.ProteinGramsPer100G * factor;
                    var fRaw = line.Ingredient.FatGramsPer100G * factor;
                    var cRaw = line.Ingredient.CarbohydrateGramsPer100G * factor;

                    pKcal += kcalRaw;
                    pP += pRaw;
                    pF += fRaw;
                    pC += cRaw;

                    ingDetails.Add(new PortionIngredientDetail(
                        IngredientId: line.IngredientId,
                        IngredientName: line.Ingredient.Name,
                        GramsPerChild: line.GramsPerChild,
                        Kcal: Round2(kcalRaw),
                        ProteinGrams: Round2(pRaw),
                        FatGrams: Round2(fRaw),
                        CarbohydrateGrams: Round2(cRaw)));
                }

                dayKcal += pKcal;
                dayP += pP;
                dayF += pF;
                dayC += pC;

                portionDetails.Add(new MenuPortionDetail(
                    Id: p.Id,
                    ServesOn: p.ServesOn,
                    Slot: p.Slot,
                    SlotLabel: DescribeMealSlot(p.Slot),
                    DishName: p.DishName,
                    Ingredients: ingDetails,
                    Totals: ComputeTotals(pKcal, pP, pF, pC)));
            }

            if (dayPortionEntities.Count > 0)
            {
                daysWithPortions++;
                weekSumKcal += dayKcal;
                weekSumP += dayP;
                weekSumF += dayF;
                weekSumC += dayC;
            }

            var dayTotals = ComputeTotals(dayKcal, dayP, dayF, dayC);
            var dayComparison = dayPortionEntities.Count > 0
                ? CompareWithTarget(dayTotals, targetEntity)
                : EmptyComparison(targetEntity, "Chưa có món ăn cho ngày này.");

            days.Add(new DailyMenuNutrition(
                Date: date,
                DayOfWeekLabel: DescribeDayOfWeek(date.DayOfWeek),
                Portions: portionDetails,
                Totals: dayTotals,
                TargetComparison: dayComparison));
        }

        var avgTotals = daysWithPortions > 0
            ? ComputeTotals(
                weekSumKcal / daysWithPortions,
                weekSumP / daysWithPortions,
                weekSumF / daysWithPortions,
                weekSumC / daysWithPortions)
            : ComputeTotals(0m, 0m, 0m, 0m);

        var avgComparison = daysWithPortions > 0
            ? CompareWithTarget(avgTotals, targetEntity)
            : EmptyComparison(targetEntity, "Thực đơn tuần chưa có món ăn nào để đối chiếu định mức.");

        // Active students in this age group (used for both stock demand and role-scoped allergy warnings).
        var activeStudentsInGroup = await LoadActiveStudentsInAgeGroupAsync(menu.AgeGroupId, scope.Today, ct);

        // Weekly ingredient demand vs current warehouse stock (staff/management only).
        var demands = readScope.HasFullAccess
            ? await BuildIngredientDemandsAsync(portionLines.Select(x => (x.IngredientId, x.Ingredient.Name, x.GramsPerChild)).ToList(),
                activeStudentsInGroup.Count, ct)
            : [];

        // Role-scoped allergy warnings (server-side filtered!).
        var scopedStudentsForAllergy = readScope.HasFullAccess
            ? activeStudentsInGroup
            : activeStudentsInGroup
                .Where(s => readScope.AllowedStudentIds.Contains(s.StudentId)
                            || readScope.AllowedClassroomIds.Contains(s.ClassroomId))
                .ToList();

        var portionLookup = portions.ToDictionary(x => x.Id);
        var flatLines = portionLines
            .Select(x => (
                Portion: portionLookup[x.MenuPortionId],
                x.IngredientId,
                IngredientName: x.Ingredient.Name,
                x.Ingredient.DeclaredAllergens,
                x.GramsPerChild))
            .ToList();

        var allergyWarnings = await BuildAllergyWarningsAsync(scopedStudentsForAllergy, flatLines, ct);
        var studentIds = scopedStudentsForAllergy.Select(x => x.StudentId).ToArray();
        var substitutions = await db.MenuStudentSubstitutions.AsNoTracking()
            .Where(x => portionIds.Contains(x.MenuPortionId) && studentIds.Contains(x.StudentId))
            .Select(x => new StudentMenuSubstitution(x.MenuPortionId, x.StudentId, x.DishName))
            .ToListAsync(ct);

        var unverifiedIngredients = flatLines
            .Where(line => AllergenCatalog.GetDeclarationStatus(line.DeclaredAllergens) == AllergenCatalog.StatusNeedsReview)
            .GroupBy(line => new { line.IngredientId, line.IngredientName })
            .OrderBy(g => g.Key.IngredientName)
            .Select(g => new UnverifiedAllergenIngredient(
                IngredientId: g.Key.IngredientId,
                IngredientName: g.Key.IngredientName,
                UsedInDishes: g.Select(x => $"{x.Portion.ServesOn:dd/MM} ({DescribeMealSlot(x.Portion.Slot)}): {x.Portion.DishName}")
                    .Distinct()
                    .ToList()))
            .ToList();

        var allergenCheckStatus = unverifiedIngredients.Count > 0
            ? AllergenCheckNeedsReview
            : AllergenCheckVerified;
        var allergenCheckSummary = unverifiedIngredients.Count > 0
            ? $"Cần kiểm tra thông tin dị nguyên: có {unverifiedIngredients.Count} nguyên liệu trong thực đơn chưa khai báo thành phần dị nguyên."
            : "Toàn bộ nguyên liệu trong thực đơn đã được khai báo và đối chiếu dị nguyên chuẩn hóa.";

        return new WeeklyMenuDetail(
            Id: menu.Id,
            AgeGroupId: menu.AgeGroupId,
            AgeGroupCode: ageGroup.Code,
            AgeGroupName: ageGroup.Name,
            WeekStartsOn: menu.WeekStartsOn,
            WeekEndsOn: weekEnd,
            IsPublished: menu.PublishedAtUtc.HasValue,
            PublishedAtUtc: menu.PublishedAtUtc,
            CreatedByName: header.CreatedByName,
            ActiveTarget: targetSummary,
            Days: days,
            DaysWithPortionsCount: daysWithPortions,
            WeeklyAverageTotals: avgTotals,
            WeeklyAverageComparison: avgComparison,
            ActiveStudentCountInAgeGroup: readScope.HasFullAccess ? activeStudentsInGroup.Count : 0,
            IngredientDemands: demands,
            AllergyWarnings: allergyWarnings,
            AllergenCheckStatus: allergenCheckStatus,
            AllergenCheckSummary: allergenCheckSummary,
            UnverifiedAllergenIngredients: unverifiedIngredients,
            SubmittedAtUtc: menu.SubmittedAtUtc,
            Substitutions: substitutions);
    }

    public static NutritionTotals ComputeTotals(decimal kcal, decimal proteinG, decimal fatG, decimal carbG)
    {
        var proteinKcal = proteinG * 4m;
        var fatKcal = fatG * 9m;
        var carbKcal = carbG * 4m;
        var macroKcal = proteinKcal + fatKcal + carbKcal;

        decimal proteinPct = 0m, fatPct = 0m, carbPct = 0m;
        if (macroKcal > 0m)
        {
            proteinPct = Round2(proteinKcal * 100m / macroKcal);
            fatPct = Round2(fatKcal * 100m / macroKcal);
            carbPct = Round2(carbKcal * 100m / macroKcal);
        }

        return new NutritionTotals(
            Kcal: Round2(kcal),
            ProteinGrams: Round2(proteinG),
            FatGrams: Round2(fatG),
            CarbohydrateGrams: Round2(carbG),
            ProteinPercent: proteinPct,
            FatPercent: fatPct,
            CarbohydratePercent: carbPct);
    }

    public static NutritionTargetComparison CompareWithTarget(NutritionTotals totals, NutritionTarget? target)
    {
        if (target is null)
            return EmptyComparison(null, "Chưa cấu hình định mức dinh dưỡng hiệu lực cho khối tuổi này.");

        var energy = EvaluateRange(totals.Kcal, target.MinEnergyKcal, target.MaxEnergyKcal);
        var protein = EvaluateRange(totals.ProteinPercent, target.MinProteinPercent, target.MaxProteinPercent);
        var fat = EvaluateRange(totals.FatPercent, target.MinFatPercent, target.MaxFatPercent);
        var carb = EvaluateRange(totals.CarbohydratePercent, target.MinCarbohydratePercent, target.MaxCarbohydratePercent);

        var outOfRange = new[] { energy, protein, fat, carb }.Count(x => x.Status != RangeStatusInRange);
        return new NutritionTargetComparison(
            HasTarget: true,
            NutritionTargetId: target.Id,
            EffectiveFrom: target.EffectiveFrom,
            EnergyKcal: energy,
            ProteinPercent: protein,
            FatPercent: fat,
            CarbohydratePercent: carb,
            AllInRange: outOfRange == 0,
            OutOfRangeCount: outOfRange,
            Note: outOfRange == 0
                ? "Đạt toàn bộ 4 chỉ tiêu năng lượng và tỷ lệ P:L:G theo định mức khối."
                : $"Có {outOfRange}/4 chỉ tiêu nằm ngoài khoảng định mức dinh dưỡng của khối.");
    }

    /// <summary>
    /// So khớp nguyên liệu (kèm dị nguyên đã khai báo cho nguyên liệu hỗn hợp) với dị ứng của học sinh
    /// thông qua danh mục dị nguyên chuẩn hóa và bộ đồng nghĩa tiếng Việt (ví dụ "đậu phộng" ↔ "lạc").
    /// </summary>
    public static bool IsAllergenMatch(string ingredientName, string allergen, string? declaredAllergens = null) =>
        AllergenCatalog.EvaluateMatch(ingredientName, declaredAllergens, allergen).IsMatch;

    public static string NormalizeVietnamese(string? text) =>
        AllergenCatalog.NormalizeText(text);

    public static string DescribeMealSlot(MealSlot slot) => slot switch
    {
        MealSlot.Breakfast => "Bữa sáng",
        MealSlot.Lunch => "Bữa trưa",
        MealSlot.AfternoonSnack => "Bữa xế / phụ",
        _ => slot.ToString()
    };

    public static string DescribeDayOfWeek(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Monday => "Thứ 2",
        DayOfWeek.Tuesday => "Thứ 3",
        DayOfWeek.Wednesday => "Thứ 4",
        DayOfWeek.Thursday => "Thứ 5",
        DayOfWeek.Friday => "Thứ 6",
        DayOfWeek.Saturday => "Thứ 7",
        DayOfWeek.Sunday => "Chủ nhật",
        _ => dow.ToString()
    };

    private static NutritionTargetComparison EmptyComparison(NutritionTarget? target, string note) =>
        new(
            HasTarget: target is not null,
            NutritionTargetId: target?.Id,
            EffectiveFrom: target?.EffectiveFrom,
            EnergyKcal: null,
            ProteinPercent: null,
            FatPercent: null,
            CarbohydratePercent: null,
            AllInRange: false,
            OutOfRangeCount: 0,
            Note: note);

    private static MetricRangeEvaluation EvaluateRange(decimal actual, decimal min, decimal max)
    {
        var rounded = Round2(actual);
        if (rounded < min)
            return new(rounded, min, max, RangeStatusBelowMin, "Thấp hơn định mức");
        if (rounded > max)
            return new(rounded, min, max, RangeStatusAboveMax, "Vượt định mức");
        return new(rounded, min, max, RangeStatusInRange, "Đạt định mức");
    }

    private static List<PortionIngredientInput> NormalizePortionIngredients(IReadOnlyList<PortionIngredientInput>? ingredients)
    {
        if (ingredients is null || ingredients.Count == 0)
            throw new CareFailure(400, "Món ăn cần có ít nhất một nguyên liệu định lượng.");

        var result = new List<PortionIngredientInput>(ingredients.Count);
        var seen = new HashSet<long>();
        foreach (var item in ingredients)
        {
            if (item.IngredientId <= 0)
                throw new CareFailure(400, "Mã nguyên liệu không hợp lệ.");
            if (!seen.Add(item.IngredientId))
                throw new CareFailure(400, "Mỗi nguyên liệu chỉ được khai báo một lần trong cùng một món ăn.");
            var grams = Math.Round(item.GramsPerChild, 3, MidpointRounding.AwayFromZero);
            if (grams <= 0m || grams > MaxGramsPerChild)
                throw new CareFailure(400, $"Định lượng mỗi trẻ (gram) phải lớn hơn 0 và không vượt quá {MaxGramsPerChild:0.###} g.");
            result.Add(new PortionIngredientInput(item.IngredientId, grams));
        }

        return result;
    }

    private async Task EnsureIngredientsExistAsync(IReadOnlyList<PortionIngredientInput> items, CancellationToken ct)
    {
        var ids = items.Select(x => x.IngredientId).ToList();
        var existingCount = await db.Ingredients.AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .CountAsync(ct);
        if (existingCount != ids.Count)
            throw new CareFailure(404, "Một hoặc nhiều nguyên liệu được chọn không tồn tại trong hệ thống.");
    }

    private static void ValidateServesOnInWeek(DateOnly servesOn, DateOnly weekStartsOn)
    {
        var weekEnd = weekStartsOn.AddDays(6);
        if (servesOn < weekStartsOn || servesOn > weekEnd)
            throw new CareFailure(400,
                $"Ngày phục vụ ({servesOn:dd/MM/yyyy}) phải nằm trong tuần thực đơn ({weekStartsOn:dd/MM/yyyy} – {weekEnd:dd/MM/yyyy}).");
    }

    private async Task<MenuReadScope> ResolveMenuReadScopeAsync(long actor, CancellationToken ct)
    {
        if (await scope.IsHealthOrManagement(actor, ct))
            return new MenuReadScope(HasFullAccess: true, [], [], []);

        var today = scope.Today;
        var teacherClassrooms = await (from a in scope.Assignments(actor, today)
                                       join c in db.Classrooms.AsNoTracking() on a.ClassroomId equals c.Id
                                       select new { c.Id, c.AgeGroupId })
            .Distinct()
            .ToListAsync(ct);

        var guardianStudents = await db.GuardianStudents.AsNoTracking()
            .Where(x => x.GuardianUserId == actor)
            .Select(x => x.StudentId)
            .Distinct()
            .ToListAsync(ct);

        var guardianAgeGroups = guardianStudents.Count == 0
            ? []
            : await (from p in scope.Placements(today)
                     join c in db.Classrooms.AsNoTracking() on p.ClassroomId equals c.Id
                     where guardianStudents.Contains(p.StudentId)
                     select c.AgeGroupId)
                .Distinct()
                .ToListAsync(ct);

        var allowedClassrooms = teacherClassrooms.Select(x => x.Id).ToHashSet();
        var allowedAgeGroups = teacherClassrooms.Select(x => x.AgeGroupId)
            .Concat(guardianAgeGroups)
            .ToHashSet();
        var allowedStudents = guardianStudents.ToHashSet();

        return new MenuReadScope(
            HasFullAccess: false,
            AllowedAgeGroupIds: allowedAgeGroups,
            AllowedClassroomIds: allowedClassrooms,
            AllowedStudentIds: allowedStudents);
    }

    private async Task<List<ActiveGroupStudent>> LoadActiveStudentsInAgeGroupAsync(
        long ageGroupId, DateOnly day, CancellationToken ct)
    {
        var rows = await (from p in scope.Placements(day)
                          join c in db.Classrooms.AsNoTracking() on p.ClassroomId equals c.Id
                          join s in db.Students.AsNoTracking() on p.StudentId equals s.Id
                          where c.AgeGroupId == ageGroupId
                          orderby c.Name, s.FullName, p.StartsOn descending, p.Id descending
                          select new ActiveGroupStudent(s.Id, s.Code, s.FullName, c.Id, c.Name))
            .ToListAsync(ct);

        return rows
            .GroupBy(x => x.StudentId)
            .Select(g => g.First())
            .ToList();
    }

    private async Task<IReadOnlyList<WeeklyIngredientDemandItem>> BuildIngredientDemandsAsync(
        IReadOnlyList<(long IngredientId, string IngredientName, decimal GramsPerChild)> lines,
        int activeStudentCount,
        CancellationToken ct)
    {
        if (lines.Count == 0)
            return [];

        var grouped = lines
            .GroupBy(x => new { x.IngredientId, x.IngredientName })
            .Select(g => new
            {
                g.Key.IngredientId,
                g.Key.IngredientName,
                GramsPerChildTotal = Math.Round(g.Sum(x => x.GramsPerChild), 3, MidpointRounding.AwayFromZero)
            })
            .OrderBy(x => x.IngredientName)
            .ToList();

        var ids = grouped.Select(x => x.IngredientId).ToList();
        var stocks = (await db.IngredientMovements.AsNoTracking()
            .Where(x => ids.Contains(x.IngredientId))
            .GroupBy(x => x.IngredientId)
            .Select(g => new { IngredientId = g.Key, Stock = g.Sum(x => x.QuantityChangeGrams) })
            .ToListAsync(ct))
            .ToDictionary(x => x.IngredientId, x => Math.Round(x.Stock, 3, MidpointRounding.AwayFromZero));

        return grouped.Select(item =>
        {
            stocks.TryGetValue(item.IngredientId, out var currentStock);
            var estimatedTotal = Math.Round(item.GramsPerChildTotal * activeStudentCount, 3, MidpointRounding.AwayFromZero);
            var shortage = Math.Max(0m, Math.Round(estimatedTotal - currentStock, 3, MidpointRounding.AwayFromZero));
            return new WeeklyIngredientDemandItem(
                IngredientId: item.IngredientId,
                IngredientName: item.IngredientName,
                GramsPerChildTotal: item.GramsPerChildTotal,
                ActiveStudentCount: activeStudentCount,
                EstimatedTotalGrams: estimatedTotal,
                CurrentStockGrams: currentStock,
                ShortageGrams: shortage,
                IsSufficient: currentStock >= estimatedTotal);
        }).ToList();
    }

    private async Task<IReadOnlyList<MenuAllergyWarning>> BuildAllergyWarningsAsync(
        IReadOnlyList<ActiveGroupStudent> scopedStudents,
        IReadOnlyList<(MenuPortion Portion, long IngredientId, string IngredientName, string? DeclaredAllergens, decimal GramsPerChild)> flatLines,
        CancellationToken ct)
    {
        if (scopedStudents.Count == 0 || flatLines.Count == 0)
            return [];

        var studentMap = scopedStudents.ToDictionary(x => x.StudentId);
        var studentIds = studentMap.Keys.ToList();

        var allergies = await db.StudentAllergies.AsNoTracking()
            .Where(x => studentIds.Contains(x.StudentId))
            .OrderBy(x => x.StudentId)
            .ThenBy(x => x.Allergen)
            .ToListAsync(ct);

        if (allergies.Count == 0)
            return [];

        var warnings = new List<MenuAllergyWarning>();
        foreach (var allergy in allergies)
        {
            var matched = flatLines
                .Select(line => (Line: line, Match: AllergenCatalog.EvaluateMatch(line.IngredientName, line.DeclaredAllergens, allergy.Allergen)))
                .Where(x => x.Match.IsMatch)
                .Select(x => new MenuAllergyMatchedItem(
                    PortionId: x.Line.Portion.Id,
                    ServesOn: x.Line.Portion.ServesOn,
                    Slot: x.Line.Portion.Slot,
                    SlotLabel: DescribeMealSlot(x.Line.Portion.Slot),
                    DishName: x.Line.Portion.DishName,
                    IngredientId: x.Line.IngredientId,
                    IngredientName: x.Line.IngredientName,
                    GramsPerChild: x.Line.GramsPerChild,
                    MatchSource: x.Match.MatchSource,
                    MatchSourceLabel: x.Match.MatchSourceLabel,
                    MatchedCanonicalCode: x.Match.MatchedCanonicalCode))
                .OrderBy(x => x.ServesOn)
                .ThenBy(x => x.Slot)
                .ThenBy(x => x.DishName)
                .ToList();

            if (matched.Count == 0)
                continue;

            var student = studentMap[allergy.StudentId];
            warnings.Add(new MenuAllergyWarning(
                StudentId: student.StudentId,
                StudentCode: student.StudentCode,
                StudentName: student.StudentName,
                ClassroomId: student.ClassroomId,
                ClassroomName: student.ClassroomName,
                AllergyId: allergy.Id,
                Allergen: allergy.Allergen,
                Instructions: allergy.Instructions,
                MatchedItems: matched));
        }

        return warnings
            .OrderBy(x => x.ClassroomName)
            .ThenBy(x => x.StudentName)
            .ThenBy(x => x.Allergen)
            .ToList();
    }

    private async Task<List<long>> CollectMenuPublishRecipientsAsync(long ageGroupId, DateOnly day, CancellationToken ct)
    {
        var classroomIds = await db.Classrooms.AsNoTracking()
            .Where(x => x.AgeGroupId == ageGroupId)
            .Select(x => x.Id)
            .ToListAsync(ct);
        if (classroomIds.Count == 0)
            return [];

        var teacherIds = await db.ClassAssignments.AsNoTracking()
            .Where(x => classroomIds.Contains(x.ClassroomId) && x.StartsOn <= day && (x.EndsOn == null || x.EndsOn >= day))
            .Select(x => x.StaffUserId)
            .Distinct()
            .ToListAsync(ct);

        var studentIds = await scope.Placements(day)
            .Where(x => classroomIds.Contains(x.ClassroomId))
            .Select(x => x.StudentId)
            .Distinct()
            .ToListAsync(ct);

        var guardianIds = studentIds.Count == 0
            ? []
            : await db.GuardianStudents.AsNoTracking()
                .Where(x => studentIds.Contains(x.StudentId))
                .Select(x => x.GuardianUserId)
                .Distinct()
                .ToListAsync(ct);

        return teacherIds.Concat(guardianIds).Distinct().ToList();
    }

    private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed record MenuReadScope(
        bool HasFullAccess,
        HashSet<long> AllowedAgeGroupIds,
        HashSet<long> AllowedClassroomIds,
        HashSet<long> AllowedStudentIds);

    private sealed record ActiveGroupStudent(
        long StudentId,
        string StudentCode,
        string StudentName,
        long ClassroomId,
        string ClassroomName);
}
