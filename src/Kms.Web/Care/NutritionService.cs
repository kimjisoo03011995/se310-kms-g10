using System.Globalization;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Care;

public sealed class NutritionService(KmsDbContext db, CareScope scope)
{
    public const string MovementTypeStockIn = "StockIn";
    public const string MovementTypeStockOut = "StockOut";

    public const string AuditActionIngredientCreate = "care.ingredient.create";
    public const string AuditActionIngredientUpdate = "care.ingredient.update";
    public const string AuditActionStockIn = "care.inventory.stock_in";
    public const string AuditActionStockOut = "care.inventory.stock_out";
    public const string AuditActionNutritionTargetCreate = "care.nutrition_target.create";
    public const string AuditActionNutritionTargetUpdate = "care.nutrition_target.update";

    private const decimal MaxEnergyKcalPer100G = 10000m;
    private const decimal MaxMacroGramsPer100G = 100m;
    private const decimal MaxMovementGrams = 99_999_999m;
    private const int MaxTargetEnergyKcal = 10_000;

    /// <summary>
    /// Danh sách nguyên liệu kèm tồn kho hiện tại (gram) tính từ tổng ingredient_movements.
    /// Chỉ Nhân viên Y tế/Dinh dưỡng hoặc Ban Giám Hiệu được truy cập.
    /// </summary>
    public async Task<IReadOnlyList<IngredientSummary>> ListIngredientsAsync(
        long actor, string? search = null, CancellationToken ct = default)
    {
        await scope.RequireHealthOrManagement(actor, ct);

        var ingredients = await db.Ingredients.AsNoTracking()
            .OrderBy(x => x.Name)
            .ToListAsync(ct);

        var query = search?.Trim();
        if (!string.IsNullOrEmpty(query))
        {
            ingredients = ingredients
                .Where(x => x.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (ingredients.Count == 0)
            return [];

        var ids = ingredients.Select(x => x.Id).ToList();
        var stockStats = (await db.IngredientMovements.AsNoTracking()
            .Where(x => ids.Contains(x.IngredientId))
            .GroupBy(x => x.IngredientId)
            .Select(g => new
            {
                IngredientId = g.Key,
                StockGrams = g.Sum(x => x.QuantityChangeGrams),
                Count = g.Count(),
                LastAtUtc = g.Max(x => x.RecordedAtUtc)
            })
            .ToListAsync(ct))
            .ToDictionary(x => x.IngredientId);

        return ingredients.Select(x =>
        {
            stockStats.TryGetValue(x.Id, out var stat);
            var stock = stat is null ? 0m : Math.Round(stat.StockGrams, 3, MidpointRounding.AwayFromZero);
            return new IngredientSummary(
                Id: x.Id,
                Name: x.Name,
                EnergyKcalPer100G: x.EnergyKcalPer100G,
                ProteinGramsPer100G: x.ProteinGramsPer100G,
                FatGramsPer100G: x.FatGramsPer100G,
                CarbohydrateGramsPer100G: x.CarbohydrateGramsPer100G,
                CurrentStockGrams: stock,
                MovementCount: stat?.Count ?? 0,
                LastMovementAtUtc: stat?.LastAtUtc);
        }).ToList();
    }

    public async Task<IngredientSummary> CreateIngredientAsync(
        long actor,
        string? name,
        decimal energyKcalPer100G,
        decimal proteinGramsPer100G,
        decimal fatGramsPer100G,
        decimal carbohydrateGramsPer100G,
        CancellationToken ct = default)
    {
        await scope.RequireHealthOrManagement(actor, ct);
        var cleanName = CareScope.Text(name, 120, "Tên nguyên liệu");
        ValidateIngredientNutrition(energyKcalPer100G, proteinGramsPer100G, fatGramsPer100G, carbohydrateGramsPer100G);

        var existingNames = await db.Ingredients.AsNoTracking()
            .Select(x => x.Name)
            .ToListAsync(ct);
        if (existingNames.Any(x => string.Equals(x.Trim(), cleanName, StringComparison.OrdinalIgnoreCase)))
            throw new CareFailure(409, $"Nguyên liệu \"{cleanName}\" đã tồn tại trong hệ thống.");

        var now = scope.UtcNow;
        var ingredient = new Ingredient
        {
            Name = cleanName,
            EnergyKcalPer100G = Math.Round(energyKcalPer100G, 3, MidpointRounding.AwayFromZero),
            ProteinGramsPer100G = Math.Round(proteinGramsPer100G, 3, MidpointRounding.AwayFromZero),
            FatGramsPer100G = Math.Round(fatGramsPer100G, 3, MidpointRounding.AwayFromZero),
            CarbohydrateGramsPer100G = Math.Round(carbohydrateGramsPer100G, 3, MidpointRounding.AwayFromZero)
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Ingredients.Add(ingredient);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw new CareFailure(409, $"Nguyên liệu \"{cleanName}\" đã tồn tại trong hệ thống.");
        }

        scope.Audit(actor, AuditActionIngredientCreate, "Ingredient",
            ingredient.Id.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new IngredientSummary(
            Id: ingredient.Id,
            Name: ingredient.Name,
            EnergyKcalPer100G: ingredient.EnergyKcalPer100G,
            ProteinGramsPer100G: ingredient.ProteinGramsPer100G,
            FatGramsPer100G: ingredient.FatGramsPer100G,
            CarbohydrateGramsPer100G: ingredient.CarbohydrateGramsPer100G,
            CurrentStockGrams: 0m,
            MovementCount: 0,
            LastMovementAtUtc: null);
    }

    public async Task<IngredientSummary> UpdateIngredientAsync(
        long actor,
        long ingredientId,
        string? name,
        decimal energyKcalPer100G,
        decimal proteinGramsPer100G,
        decimal fatGramsPer100G,
        decimal carbohydrateGramsPer100G,
        CancellationToken ct = default)
    {
        await scope.RequireHealthOrManagement(actor, ct);
        var cleanName = CareScope.Text(name, 120, "Tên nguyên liệu");
        ValidateIngredientNutrition(energyKcalPer100G, proteinGramsPer100G, fatGramsPer100G, carbohydrateGramsPer100G);

        var now = scope.UtcNow;
        await using var tx = await scope.LockIngredient(ingredientId, ct);

        var otherNames = await db.Ingredients.AsNoTracking()
            .Where(x => x.Id != ingredientId)
            .Select(x => x.Name)
            .ToListAsync(ct);
        if (otherNames.Any(x => string.Equals(x.Trim(), cleanName, StringComparison.OrdinalIgnoreCase)))
            throw new CareFailure(409, $"Nguyên liệu \"{cleanName}\" đã tồn tại trong hệ thống.");

        var ingredient = await db.Ingredients.SingleAsync(x => x.Id == ingredientId, ct);
        ingredient.Name = cleanName;
        ingredient.EnergyKcalPer100G = Math.Round(energyKcalPer100G, 3, MidpointRounding.AwayFromZero);
        ingredient.ProteinGramsPer100G = Math.Round(proteinGramsPer100G, 3, MidpointRounding.AwayFromZero);
        ingredient.FatGramsPer100G = Math.Round(fatGramsPer100G, 3, MidpointRounding.AwayFromZero);
        ingredient.CarbohydrateGramsPer100G = Math.Round(carbohydrateGramsPer100G, 3, MidpointRounding.AwayFromZero);

        scope.Audit(actor, AuditActionIngredientUpdate, "Ingredient",
            ingredient.Id.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw new CareFailure(409, $"Nguyên liệu \"{cleanName}\" đã tồn tại trong hệ thống.");
        }

        var stat = await db.IngredientMovements.AsNoTracking()
            .Where(x => x.IngredientId == ingredientId)
            .GroupBy(x => x.IngredientId)
            .Select(g => new
            {
                StockGrams = g.Sum(x => x.QuantityChangeGrams),
                Count = g.Count(),
                LastAtUtc = g.Max(x => x.RecordedAtUtc)
            })
            .SingleOrDefaultAsync(ct);

        await tx.CommitAsync(ct);

        return new IngredientSummary(
            Id: ingredient.Id,
            Name: ingredient.Name,
            EnergyKcalPer100G: ingredient.EnergyKcalPer100G,
            ProteinGramsPer100G: ingredient.ProteinGramsPer100G,
            FatGramsPer100G: ingredient.FatGramsPer100G,
            CarbohydrateGramsPer100G: ingredient.CarbohydrateGramsPer100G,
            CurrentStockGrams: stat is null ? 0m : Math.Round(stat.StockGrams, 3, MidpointRounding.AwayFromZero),
            MovementCount: stat?.Count ?? 0,
            LastMovementAtUtc: stat?.LastAtUtc);
    }

    /// <summary>
    /// Ghi nhận phiếu nhập (+gram) hoặc xuất (-gram) kho nguyên liệu.
    /// Khóa dòng ingredients bằng FOR UPDATE trong transaction để đảm bảo xuất kho không bao giờ làm âm tồn kho.
    /// </summary>
    public async Task<IngredientMovementResult> RecordIngredientMovementAsync(
        long actor,
        long ingredientId,
        decimal quantityChangeGrams,
        string? reason,
        CancellationToken ct = default)
    {
        await scope.RequireHealthOrManagement(actor, ct);
        var delta = Math.Round(quantityChangeGrams, 3, MidpointRounding.AwayFromZero);
        if (delta == 0m)
            throw new CareFailure(400, "Số lượng nhập/xuất kho phải khác 0 gram.");
        if (Math.Abs(delta) > MaxMovementGrams)
            throw new CareFailure(400, $"Số lượng nhập/xuất kho mỗi phiếu không vượt quá {MaxMovementGrams:N0} gram.");

        var cleanReason = CareScope.Text(reason, 200, "Lý do nhập/xuất kho");
        var now = scope.UtcNow;

        await using var tx = await scope.LockIngredient(ingredientId, ct);
        var ingredient = await db.Ingredients.AsNoTracking().SingleAsync(x => x.Id == ingredientId, ct);

        var currentStock = await db.IngredientMovements
            .Where(x => x.IngredientId == ingredientId)
            .SumAsync(x => (decimal?)x.QuantityChangeGrams, ct) ?? 0m;
        currentStock = Math.Round(currentStock, 3, MidpointRounding.AwayFromZero);

        var nextStock = Math.Round(currentStock + delta, 3, MidpointRounding.AwayFromZero);
        if (delta < 0m && nextStock < 0m)
        {
            throw new CareFailure(409,
                $"Không đủ tồn kho cho nguyên liệu \"{ingredient.Name}\". " +
                $"Tồn hiện tại: {currentStock:0.###} g, yêu cầu xuất: {Math.Abs(delta):0.###} g.");
        }

        var movement = new IngredientMovement
        {
            IngredientId = ingredientId,
            RecordedById = actor,
            QuantityChangeGrams = delta,
            Reason = cleanReason,
            RecordedAtUtc = now
        };
        db.IngredientMovements.Add(movement);
        await db.SaveChangesAsync(ct);

        var isStockIn = delta > 0m;
        scope.Audit(
            actor,
            isStockIn ? AuditActionStockIn : AuditActionStockOut,
            "IngredientMovement",
            $"{ingredientId}:{movement.Id}",
            isStockIn ? "StockIn" : "StockOut",
            now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new IngredientMovementResult(
            MovementId: movement.Id,
            IngredientId: ingredient.Id,
            IngredientName: ingredient.Name,
            QuantityChangeGrams: delta,
            MovementType: isStockIn ? MovementTypeStockIn : MovementTypeStockOut,
            PreviousStockGrams: currentStock,
            CurrentStockGrams: nextStock,
            Reason: cleanReason,
            RecordedAtUtc: now);
    }

    public async Task<IngredientMovementHistory> GetIngredientMovementsAsync(
        long actor, long ingredientId, int limit = 100, CancellationToken ct = default)
    {
        await scope.RequireHealthOrManagement(actor, ct);
        var ingredient = await db.Ingredients.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == ingredientId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy nguyên liệu.");

        var safeLimit = Math.Clamp(limit, 1, 500);
        var stat = await db.IngredientMovements.AsNoTracking()
            .Where(x => x.IngredientId == ingredientId)
            .GroupBy(x => x.IngredientId)
            .Select(g => new
            {
                StockGrams = g.Sum(x => x.QuantityChangeGrams),
                Count = g.Count(),
                LastAtUtc = g.Max(x => x.RecordedAtUtc)
            })
            .SingleOrDefaultAsync(ct);

        var movements = await (from m in db.IngredientMovements.AsNoTracking()
                               join u in db.Users.AsNoTracking() on m.RecordedById equals u.Id
                               where m.IngredientId == ingredientId
                               orderby m.RecordedAtUtc descending, m.Id descending
                               select new IngredientMovementItem(
                                   m.Id,
                                   m.IngredientId,
                                   m.QuantityChangeGrams,
                                   m.QuantityChangeGrams >= 0m ? MovementTypeStockIn : MovementTypeStockOut,
                                   m.Reason,
                                   u.DisplayName,
                                   m.RecordedAtUtc))
            .Take(safeLimit)
            .ToListAsync(ct);

        var summary = new IngredientSummary(
            Id: ingredient.Id,
            Name: ingredient.Name,
            EnergyKcalPer100G: ingredient.EnergyKcalPer100G,
            ProteinGramsPer100G: ingredient.ProteinGramsPer100G,
            FatGramsPer100G: ingredient.FatGramsPer100G,
            CarbohydrateGramsPer100G: ingredient.CarbohydrateGramsPer100G,
            CurrentStockGrams: stat is null ? 0m : Math.Round(stat.StockGrams, 3, MidpointRounding.AwayFromZero),
            MovementCount: stat?.Count ?? 0,
            LastMovementAtUtc: stat?.LastAtUtc);

        return new IngredientMovementHistory(summary, movements);
    }

    /// <summary>
    /// Lấy danh sách định mức dinh dưỡng đang hiệu lực và lịch sử theo từng khối tuổi (AgeGroup).
    /// </summary>
    public async Task<NutritionTargetsOverview> ListNutritionTargetsAsync(
        long actor, long? ageGroupId = null, DateOnly? asOf = null, CancellationToken ct = default)
    {
        await scope.RequireHealthOrManagement(actor, ct);
        var referenceDate = asOf ?? scope.Today;

        var ageGroupQuery = db.AgeGroups.AsNoTracking();
        if (ageGroupId.HasValue)
            ageGroupQuery = ageGroupQuery.Where(x => x.Id == ageGroupId.Value);

        var ageGroups = await ageGroupQuery
            .OrderBy(x => x.MinimumCompletedMonths)
            .ThenBy(x => x.Code)
            .ToListAsync(ct);

        if (ageGroupId.HasValue && ageGroups.Count == 0)
            throw new CareFailure(404, "Không tìm thấy khối tuổi.");

        var ageGroupIds = ageGroups.Select(x => x.Id).ToList();
        var targets = ageGroupIds.Count == 0
            ? []
            : await db.NutritionTargets.AsNoTracking()
                .Where(x => ageGroupIds.Contains(x.AgeGroupId))
                .OrderByDescending(x => x.EffectiveFrom)
                .ThenByDescending(x => x.Id)
                .ToListAsync(ct);

        var targetsByGroup = targets
            .GroupBy(x => x.AgeGroupId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var activeIds = new HashSet<long>();
        var activeList = new List<AgeGroupActiveNutritionTarget>(ageGroups.Count);
        var history = new List<NutritionTargetSummary>(targets.Count);

        foreach (var group in ageGroups)
        {
            var groupTargets = targetsByGroup.TryGetValue(group.Id, out var list) ? list : [];
            var activeRow = groupTargets
                .Where(x => x.EffectiveFrom <= referenceDate)
                .OrderByDescending(x => x.EffectiveFrom)
                .ThenByDescending(x => x.Id)
                .FirstOrDefault();

            if (activeRow is not null)
                activeIds.Add(activeRow.Id);

            NutritionTargetSummary? activeSummary = activeRow is null
                ? null
                : MapTarget(activeRow, group, isActive: true);

            activeList.Add(new AgeGroupActiveNutritionTarget(
                AgeGroupId: group.Id,
                AgeGroupCode: group.Code,
                AgeGroupName: group.Name,
                MinimumCompletedMonths: group.MinimumCompletedMonths,
                MaximumCompletedMonths: group.MaximumCompletedMonths,
                ActiveTarget: activeSummary));

            foreach (var row in groupTargets)
                history.Add(MapTarget(row, group, isActive: activeIds.Contains(row.Id)));
        }

        return new NutritionTargetsOverview(referenceDate, activeList, history);
    }

    /// <summary>
    /// Tạo mới hoặc cập nhật định mức dinh dưỡng cho một khối tuổi theo ngày hiệu lực (EffectiveFrom).
    /// Nếu truyền targetId thì cập nhật bản ghi đó (kiểm tra không trùng khóa AgeGroupId + EffectiveFrom);
    /// nếu không truyền targetId thì upsert theo cặp (AgeGroupId, EffectiveFrom).
    /// </summary>
    public async Task<NutritionTargetSummary> UpsertNutritionTargetAsync(
        long actor,
        long ageGroupId,
        DateOnly effectiveFrom,
        int minEnergyKcal,
        int maxEnergyKcal,
        decimal minProteinPercent,
        decimal maxProteinPercent,
        decimal minFatPercent,
        decimal maxFatPercent,
        decimal minCarbohydratePercent,
        decimal maxCarbohydratePercent,
        long? targetId = null,
        CancellationToken ct = default)
    {
        await scope.RequireHealthOrManagement(actor, ct);
        ValidateNutritionTarget(
            effectiveFrom,
            minEnergyKcal, maxEnergyKcal,
            minProteinPercent, maxProteinPercent,
            minFatPercent, maxFatPercent,
            minCarbohydratePercent, maxCarbohydratePercent);

        var now = scope.UtcNow;
        await using var tx = await scope.LockAgeGroup(ageGroupId, ct);
        var group = await db.AgeGroups.AsNoTracking().SingleAsync(x => x.Id == ageGroupId, ct);

        NutritionTarget entity;
        bool isUpdate;

        if (targetId.HasValue)
        {
            entity = await db.NutritionTargets.SingleOrDefaultAsync(x => x.Id == targetId.Value, ct)
                ?? throw new CareFailure(404, "Không tìm thấy định mức dinh dưỡng cần cập nhật.");
            var conflict = await db.NutritionTargets.AsNoTracking()
                .AnyAsync(x => x.Id != targetId.Value && x.AgeGroupId == ageGroupId && x.EffectiveFrom == effectiveFrom, ct);
            if (conflict)
                throw new CareFailure(409, $"Khối \"{group.Name}\" đã có định mức dinh dưỡng áp dụng từ ngày {effectiveFrom:dd/MM/yyyy}.");

            entity.AgeGroupId = ageGroupId;
            entity.EffectiveFrom = effectiveFrom;
            isUpdate = true;
        }
        else
        {
            var existing = await db.NutritionTargets
                .SingleOrDefaultAsync(x => x.AgeGroupId == ageGroupId && x.EffectiveFrom == effectiveFrom, ct);
            if (existing is not null)
            {
                entity = existing;
                isUpdate = true;
            }
            else
            {
                entity = new NutritionTarget
                {
                    AgeGroupId = ageGroupId,
                    EffectiveFrom = effectiveFrom
                };
                db.NutritionTargets.Add(entity);
                isUpdate = false;
            }
        }

        entity.MinEnergyKcal = minEnergyKcal;
        entity.MaxEnergyKcal = maxEnergyKcal;
        entity.MinProteinPercent = Math.Round(minProteinPercent, 2, MidpointRounding.AwayFromZero);
        entity.MaxProteinPercent = Math.Round(maxProteinPercent, 2, MidpointRounding.AwayFromZero);
        entity.MinFatPercent = Math.Round(minFatPercent, 2, MidpointRounding.AwayFromZero);
        entity.MaxFatPercent = Math.Round(maxFatPercent, 2, MidpointRounding.AwayFromZero);
        entity.MinCarbohydratePercent = Math.Round(minCarbohydratePercent, 2, MidpointRounding.AwayFromZero);
        entity.MaxCarbohydratePercent = Math.Round(maxCarbohydratePercent, 2, MidpointRounding.AwayFromZero);

        await db.SaveChangesAsync(ct);

        scope.Audit(
            actor,
            isUpdate ? AuditActionNutritionTargetUpdate : AuditActionNutritionTargetCreate,
            "NutritionTarget",
            entity.Id.ToString(CultureInfo.InvariantCulture),
            "Succeeded",
            now);
        await db.SaveChangesAsync(ct);

        var latestEffectiveId = await db.NutritionTargets.AsNoTracking()
            .Where(x => x.AgeGroupId == ageGroupId && x.EffectiveFrom <= scope.Today)
            .OrderByDescending(x => x.EffectiveFrom)
            .ThenByDescending(x => x.Id)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(ct);

        await tx.CommitAsync(ct);
        return MapTarget(entity, group, isActive: latestEffectiveId == entity.Id);
    }

    /// <summary>
    /// Lấy định mức dinh dưỡng đang có hiệu lực cho một khối tuổi tại ngày chỉ định (dùng chung cho tính khẩu phần thực đơn).
    /// </summary>
    public async Task<NutritionTarget?> GetEffectiveNutritionTargetAsync(
        long ageGroupId, DateOnly date, CancellationToken ct = default) =>
        await db.NutritionTargets.AsNoTracking()
            .Where(x => x.AgeGroupId == ageGroupId && x.EffectiveFrom <= date)
            .OrderByDescending(x => x.EffectiveFrom)
            .ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);

    private static NutritionTargetSummary MapTarget(NutritionTarget row, AgeGroup group, bool isActive) =>
        new(
            Id: row.Id,
            AgeGroupId: row.AgeGroupId,
            AgeGroupCode: group.Code,
            AgeGroupName: group.Name,
            EffectiveFrom: row.EffectiveFrom,
            MinEnergyKcal: row.MinEnergyKcal,
            MaxEnergyKcal: row.MaxEnergyKcal,
            MinProteinPercent: row.MinProteinPercent,
            MaxProteinPercent: row.MaxProteinPercent,
            MinFatPercent: row.MinFatPercent,
            MaxFatPercent: row.MaxFatPercent,
            MinCarbohydratePercent: row.MinCarbohydratePercent,
            MaxCarbohydratePercent: row.MaxCarbohydratePercent,
            IsActive: isActive);

    private static void ValidateIngredientNutrition(
        decimal energyKcalPer100G,
        decimal proteinGramsPer100G,
        decimal fatGramsPer100G,
        decimal carbohydrateGramsPer100G)
    {
        if (energyKcalPer100G < 0m || energyKcalPer100G > MaxEnergyKcalPer100G)
            throw new CareFailure(400, $"Năng lượng (kcal/100g) phải từ 0 đến {MaxEnergyKcalPer100G:0.###}.");
        if (proteinGramsPer100G < 0m || proteinGramsPer100G > MaxMacroGramsPer100G)
            throw new CareFailure(400, "Hàm lượng đạm (Protein g/100g) phải từ 0 đến 100.");
        if (fatGramsPer100G < 0m || fatGramsPer100G > MaxMacroGramsPer100G)
            throw new CareFailure(400, "Hàm lượng béo (Lipid/Fat g/100g) phải từ 0 đến 100.");
        if (carbohydrateGramsPer100G < 0m || carbohydrateGramsPer100G > MaxMacroGramsPer100G)
            throw new CareFailure(400, "Hàm lượng bột đường (Glucid/Carbohydrate g/100g) phải từ 0 đến 100.");
    }

    private static void ValidateNutritionTarget(
        DateOnly effectiveFrom,
        int minEnergyKcal,
        int maxEnergyKcal,
        decimal minProteinPercent,
        decimal maxProteinPercent,
        decimal minFatPercent,
        decimal maxFatPercent,
        decimal minCarbohydratePercent,
        decimal maxCarbohydratePercent)
    {
        if (effectiveFrom == default)
            throw new CareFailure(400, "Ngày áp dụng định mức dinh dưỡng không hợp lệ.");
        if (minEnergyKcal <= 0 || maxEnergyKcal < minEnergyKcal || maxEnergyKcal > MaxTargetEnergyKcal)
            throw new CareFailure(400, $"Năng lượng mục tiêu phải thỏa mãn 0 < Min <= Max <= {MaxTargetEnergyKcal} kcal.");

        ValidatePercentRange(minProteinPercent, maxProteinPercent, "Tỷ lệ đạm (% Protein)");
        ValidatePercentRange(minFatPercent, maxFatPercent, "Tỷ lệ béo (% Lipid)");
        ValidatePercentRange(minCarbohydratePercent, maxCarbohydratePercent, "Tỷ lệ bột đường (% Glucid)");
    }

    private static void ValidatePercentRange(decimal min, decimal max, string label)
    {
        if (min < 0m || max > 100m || max < min)
            throw new CareFailure(400, $"{label} phải thỏa mãn 0 <= Min <= Max <= 100.");
    }
}
