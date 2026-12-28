using Kms.Web.Attendance;
using Kms.Web.Care;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.School;

internal static class DemoReportingData
{
    internal static async Task RunAsync(IServiceProvider services, IHostEnvironment environment)
    {
        await using var serviceScope = services.CreateAsyncScope();
        var provider = serviceScope.ServiceProvider;
        var db = provider.GetRequiredService<KmsDbContext>();
        if (!environment.IsDevelopment() || !db.Database.GetDbConnection().Database.EndsWith("_demo", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Reporting sample data requires a development database ending in _demo.");

        var scope = provider.GetRequiredService<AttendanceScope>();
        var today = scope.Today;
        var nutritionActor = await db.Users.Where(x => x.NormalizedUserName == "YTE" || x.NormalizedUserName == "G10-YTE")
            .Select(x => x.Id).SingleAsync();
        var managementActor = await db.Users.Where(x => x.NormalizedUserName == "BGH" || x.NormalizedUserName == "G10-BGH")
            .Select(x => x.Id).SingleAsync();
        await AddDevicesAsync(db, today);
        var health = provider.GetRequiredService<HealthService>();
        await AddMeasurementsAsync(db, scope, health, today, nutritionActor);
        var menus = provider.GetRequiredService<MenuPlanningService>();
        await AddMonthlyMenusAsync(db, menus, today, nutritionActor, managementActor);
    }

    private static async Task AddDevicesAsync(KmsDbContext db, DateOnly today)
    {
        var year = await db.SchoolYears.Where(x => x.StartsOn <= today && x.EndsOn >= today)
            .OrderByDescending(x => x.StartsOn).FirstAsync();
        var rooms = await db.Classrooms.Where(x => x.SchoolYearId == year.Id).OrderBy(x => x.Id).ToListAsync();
        var middleGroup = await db.AgeGroups.SingleAsync(x => x.Code == "GCHOI");
        if (rooms.All(x => x.AgeGroupId != middleGroup.Id))
        {
            var room = new Classroom { SchoolYearId = year.Id, AgeGroupId = middleGroup.Id,
                Name = "Chồi C", Code = "GCHOI-001", Capacity = middleGroup.CapacityLimit };
            db.Classrooms.Add(room);
            await db.SaveChangesAsync();
            rooms.Add(room);
        }

        var roomIds = rooms.Select(x => x.Id).ToArray();
        var covered = await db.CameraDevices.Where(x => x.IsActive && roomIds.Contains(x.ClassroomId))
            .Select(x => x.ClassroomId).Distinct().ToListAsync();
        foreach (var room in rooms.Where(x => !covered.Contains(x.Id)).Take(Math.Max(0, 3 - covered.Count)))
            db.CameraDevices.Add(new CameraDevice { ClassroomId = room.Id, Name = "Camera " + room.Name,
                RecorderKey = "G10-NVR-SIM", ChannelKey = $"{year.StartsOn.Year}-{room.Code}", RetentionDays = 30, IsActive = true });
        await db.SaveChangesAsync();
    }

    private static async Task AddMeasurementsAsync(KmsDbContext db, AttendanceScope scope, HealthService health,
        DateOnly today, long actor)
    {
        var children = await (from placement in scope.Placements(today)
                              join s in db.Students.AsNoTracking() on placement.StudentId equals s.Id
                              select s).Distinct().ToListAsync();
        var medians = await db.GrowthReferences.AsNoTracking()
            .Where(x => x.Indicator == GrowthIndicator.WeightForAge || x.Indicator == GrowthIndicator.HeightForAge)
            .ToDictionaryAsync(x => (x.Sex, x.Version, x.Indicator, x.AxisValue), x => x.M);
        var month = new DateOnly(today.Year, today.Month, 1);
        foreach (var child in children)
        {
            foreach (var period in new[] { month.AddMonths(-2), month.AddMonths(-1), month })
            {
                var end = period.AddMonths(1);
                var measuredOn = period.AddDays(12) < today ? period.AddDays(12) : today;
                if (measuredOn < child.DateOfBirth || await db.GrowthRecords.AnyAsync(x =>
                        x.StudentId == child.Id && x.MeasuredOn >= period && x.MeasuredOn < end)) continue;
                var age = HealthService.CalculateAge(child.DateOfBirth, measuredOn).CompletedMonths;
                var version = WhoGrowthReferenceCatalog.SelectVersionForCompletedMonths(age);
                if (!medians.TryGetValue((child.Sex, version, GrowthIndicator.WeightForAge, age), out var weight) ||
                    !medians.TryGetValue((child.Sex, version, GrowthIndicator.HeightForAge, age), out var height)) continue;
                var adjustment = (child.Id % 5 - 2) * 0.12m;
                await health.RecordGrowth(actor, child.Id, measuredOn, Math.Round(weight + adjustment, 2),
                    Math.Round(height + adjustment * 2, 2), age < 24 ? StatureMethod.RecumbentLength : StatureMethod.StandingHeight);
            }
        }
    }

    private static async Task AddMonthlyMenusAsync(KmsDbContext db, MenuPlanningService menus, DateOnly today,
        long author, long approver)
    {
        var first = new DateOnly(today.Year, today.Month, 1);
        var monday = first.AddDays(-((int)first.DayOfWeek + 6) % 7);
        var weeks = Enumerable.Range(0, 6).Select(i => monday.AddDays(i * 7)).Where(x => x < first.AddMonths(1)).ToArray();
        var groups = await db.AgeGroups.Select(x => new { x.Id, x.Code }).ToListAsync();
        var ingredients = await db.Ingredients.ToDictionaryAsync(x => x.Name, x => x.Id);
        var breakfasts = new[] { ("Cháo gà bí đỏ", "Thịt ức gà", "Bí đỏ"), ("Cháo thịt bằm cà rốt", "Thịt thăn heo", "Cà rốt"),
            ("Cháo trứng rau cải", "Trứng gà", "Rau cải ngọt"), ("Cháo gà cà rốt", "Thịt ức gà", "Cà rốt"),
            ("Cháo thịt bí đỏ", "Thịt thăn heo", "Bí đỏ") };
        var lunches = new[] { ("Cơm gà và cải ngọt", "Thịt ức gà", "Rau cải ngọt"), ("Cơm thịt rim và bí đỏ", "Thịt thăn heo", "Bí đỏ"),
            ("Cơm trứng và cà rốt", "Trứng gà", "Cà rốt"), ("Cơm thịt và canh cải", "Thịt thăn heo", "Rau cải ngọt"),
            ("Cơm gà và bí đỏ", "Thịt ức gà", "Bí đỏ") };

        foreach (var group in groups)
        foreach (var (week, index) in weeks.Select((week, index) => (week, index)))
        {
            var menu = await db.WeeklyMenus.SingleOrDefaultAsync(x => x.AgeGroupId == group.Id && x.WeekStartsOn == week);
            if (menu is not null && menu.CreatedById != author) continue;
            if (menu is null)
            {
                menu = new WeeklyMenu { AgeGroupId = group.Id, WeekStartsOn = week, CreatedById = author };
                db.WeeklyMenus.Add(menu);
                await db.SaveChangesAsync();
            }

            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                var existing = await db.MenuPortions.Where(x => x.WeeklyMenuId == menu.Id).ToListAsync();
                var additions = new List<(MenuPortion Portion, (string Name, decimal Grams)[] Ingredients)>();
                for (var day = 0; day < 5; day++)
                {
                    var date = week.AddDays(day);
                    var breakfast = breakfasts[(index + day) % breakfasts.Length];
                    var lunch = lunches[(2 * index + day) % lunches.Length];
                    Add(date, MealSlot.Breakfast, breakfast.Item1, [("Gạo tẻ", 40), (breakfast.Item2, 25), (breakfast.Item3, 30)]);
                    var shrimp = group.Code == "GMAM" && day == 1;
                    Add(date, MealSlot.Lunch, shrimp ? "Cơm tôm biển và bí đỏ" : lunch.Item1,
                        [("Gạo tẻ", 65), (shrimp ? "Tôm biển tươi" : lunch.Item2, 55), (shrimp ? "Bí đỏ" : lunch.Item3, 45)]);
                    if (day % 2 == 0)
                        Add(date, MealSlot.AfternoonSnack, "Sữa tươi và chuối", [("Sữa bò tươi", 120), ("Chuối chín", 50)]);
                    else
                        Add(date, MealSlot.AfternoonSnack, "Chuối chín", [("Chuối chín", 85)]);
                }
                db.MenuPortions.AddRange(additions.Select(x => x.Portion));
                await db.SaveChangesAsync();
                db.MenuPortionIngredients.AddRange(additions.SelectMany(x => x.Ingredients.Select(i => new MenuPortionIngredient
                    { MenuPortionId = x.Portion.Id, IngredientId = ingredients[i.Name], GramsPerChild = i.Grams })));
                await db.SaveChangesAsync();
                await tx.CommitAsync();

                void Add(DateOnly date, MealSlot slot, string name, (string, decimal)[] recipe)
                {
                    if (existing.All(x => x.ServesOn != date || x.Slot != slot))
                        additions.Add((new MenuPortion { WeeklyMenuId = menu.Id, ServesOn = date, Slot = slot, DishName = name }, recipe));
                }
            }

            var detail = await menus.GetWeeklyMenuDetailAsync(author, menu.Id);
            var substitutions = detail.Substitutions.Select(x => (x.StudentId, x.PortionId)).ToHashSet();
            foreach (var warning in detail.AllergyWarnings)
            foreach (var item in warning.MatchedItems)
            {
                if (!substitutions.Add((warning.StudentId, item.PortionId))) continue;
                var milk = detail.AllergyWarnings.Any(w => w.StudentId == warning.StudentId &&
                    w.MatchedItems.Any(m => m.PortionId == item.PortionId && m.MatchedCanonicalCode == "COW_MILK"));
                db.MenuStudentSubstitutions.Add(new MenuStudentSubstitution { StudentId = warning.StudentId,
                    MenuPortionId = item.PortionId, DishName = milk ? "Chuối chín và khoai lang hấp" : "Cháo gà bí đỏ nấu riêng" });
            }
            await db.SaveChangesAsync();
            if (!detail.IsPublished)
            {
                if (!detail.SubmittedAtUtc.HasValue) await menus.SubmitForApprovalAsync(author, menu.Id);
                await menus.SetPublishStatusAsync(approver, menu.Id, publish: true);
            }
        }
    }
}
