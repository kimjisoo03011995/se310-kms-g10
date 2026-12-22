using Kms.Web.Attendance;
using Kms.Web.Care;
using Kms.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.School;

internal static class SchoolDemoSeed
{
    internal static async Task Run(IServiceProvider services, IHostEnvironment environment, IConfiguration config)
    {
        if (!environment.IsDevelopment())
            throw new InvalidOperationException("Demo seed requires the Development environment.");
        var password = config["Setup:DemoPassword"];
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 128)
            throw new InvalidOperationException("Set Setup__DemoPassword to an Identity-compatible password of 12–128 characters.");

        await using var serviceScope = services.CreateAsyncScope();
        var db = serviceScope.ServiceProvider.GetRequiredService<KmsDbContext>();
        var attendance = serviceScope.ServiceProvider.GetRequiredService<AttendanceScope>();
        var database = db.Database.GetDbConnection().Database;
        if (!database.EndsWith("_demo", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Demo seed requires a MySQL database name ending in _demo.");

        var lockName = "kms-demo:" + database[..Math.Min(database.Length, 55)].ToLowerInvariant();
        await db.Database.OpenConnectionAsync();
        try
        {
            var lockResult = await db.Database.SqlQuery<int>($"SELECT GET_LOCK({lockName}, 15) AS Value").ToListAsync();
            if (lockResult.Single() != 1) throw new InvalidOperationException("Another demo seed is running. Try again.");
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync();
                var seeded = await Seed(serviceScope.ServiceProvider, config, db, attendance, password);
                await tx.CommitAsync();

                await SeedCareDemo(serviceScope.ServiceProvider, db, attendance, seeded);
                await SeedNutritionDemo(serviceScope.ServiceProvider, db, attendance, seeded);
                Console.WriteLine("G10 demo data ready: g10-bgh, g10-gv-a, g10-gv-b, g10-baomau, g10-ph-a, g10-ph-b, g10-don-ho, g10-ketoan, g10-camera, g10-yte.");
            }
            finally
            {
                await db.Database.SqlQuery<int>($"SELECT RELEASE_LOCK({lockName}) AS Value").ToListAsync();
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<SeededSchoolContext> Seed(IServiceProvider services, IConfiguration config, KmsDbContext db,
        AttendanceScope attendance, string password)
    {
        await SchoolSetup.EnsureRoles(services, config);
        var accounts = services.GetRequiredService<UserManager<KmsUser>>();
        var manager = await SchoolSetup.EnsureAccount(accounts, "g10-bgh", password, "Ban giám hiệu Demo",
            SchoolSetup.Management(config), config["Camera:ManagementRole"] ?? "SchoolManagement",
            config["Care:ManagementRole"] ?? "SchoolManagement");
        var teacherA = await SchoolSetup.EnsureAccount(accounts, "g10-gv-a", password, "Giáo viên lớp A Demo", SchoolSetup.Teacher);
        var teacherB = await SchoolSetup.EnsureAccount(accounts, "g10-gv-b", password, "Giáo viên lớp B Demo", SchoolSetup.Teacher);
        var caregiver = await SchoolSetup.EnsureAccount(accounts, "g10-baomau", password, "Bảo mẫu Demo", SchoolSetup.Caregiver);
        var familyA = await SchoolSetup.EnsureAccount(accounts, "g10-ph-a", password, "Phụ huynh lớp A Demo", SchoolSetup.Guardian);
        var familyB = await SchoolSetup.EnsureAccount(accounts, "g10-ph-b", password, "Phụ huynh lớp B Demo", SchoolSetup.Guardian);
        await SchoolSetup.EnsureAccount(accounts, "g10-don-ho", password, "Người đón hộ Demo");
        await SchoolSetup.EnsureAccount(accounts, "g10-ketoan", password, "Kế toán Demo", SchoolSetup.Accountant);
        await SchoolSetup.EnsureAccount(accounts, "g10-camera", password, "Kỹ thuật camera Demo",
            config["Camera:TechnicianRole"] ?? "CameraTechnician");
        var healthStaff = await SchoolSetup.EnsureAccount(accounts, "g10-yte", password, "Nhân viên y tế & dinh dưỡng Demo",
            SchoolSetup.Health(config));

        var today = attendance.Today;
        var yearStart = new DateOnly(today.Month >= 9 ? today.Year : today.Year - 1, 9, 1);
        var yearCode = $"G10-DEMO-{yearStart.Year}";
        var year = await db.SchoolYears.SingleOrDefaultAsync(x => x.Code == yearCode);
        if (year is null)
        {
            year = new SchoolYear { Code = yearCode, StartsOn = yearStart, EndsOn = yearStart.AddYears(1).AddDays(-1) };
            db.SchoolYears.Add(year);
        }

        var definitions = new[]
        {
            ("GNHATRE", "Nhà trẻ bé Demo", 18, 23),
            ("GNHO", "Nhà trẻ lớn Demo", 24, 35),
            ("GMAM", "Mầm Demo", 36, 47),
            ("GCHOI", "Chồi Demo", 48, 59),
            ("GLA", "Lá Demo", 60, 72)
        };
        var groups = await db.AgeGroups.ToDictionaryAsync(x => x.Code);
        foreach (var (code, name, min, max) in definitions)
        {
            if (groups.ContainsKey(code)) continue;
            if (groups.Values.Any(x => x.MinimumCompletedMonths <= max && x.MaximumCompletedMonths >= min))
                throw new InvalidOperationException("Demo age intervals overlap existing age groups. Use a separate empty demo database.");
            var group = new AgeGroup { Code = code, Name = name, MinimumCompletedMonths = min, MaximumCompletedMonths = max, CapacityLimit = 20 };
            db.AgeGroups.Add(group);
            groups.Add(code, group);
        }
        await db.SaveChangesAsync();

        var studentsBySection = new Dictionary<string, Student>(StringComparer.OrdinalIgnoreCase);
        var seeds = new[]
        {
            new DemoClass("A", "Mầm A Demo", "GMAM", 6, 36, ChildSex.Female, "Bé An Demo", teacherA, familyA),
            new DemoClass("B", "Lá B Demo", "GLA", 1, 60, ChildSex.Male, "Bé Bình Demo", teacherB, familyB)
        };
        foreach (var seed in seeds)
        {
            var roomCode = $"G10-{seed.Section}";
            var room = await db.Classrooms.SingleOrDefaultAsync(x => x.SchoolYearId == year.Id && x.Code == roomCode);
            if (room is null)
            {
                room = new Classroom { Code = roomCode, Name = seed.RoomName, SchoolYearId = year.Id,
                    AgeGroupId = groups[seed.AgeGroup].Id, Capacity = seed.Capacity };
                db.Classrooms.Add(room);
                await db.SaveChangesAsync();
            }
            await Assign(db, room.Id, seed.Teacher.Id, year, ClassStaffRole.LeadTeacher);
            if (seed.Section == "A") await Assign(db, room.Id, caregiver.Id, year, ClassStaffRole.Caregiver);

            var studentCode = $"G10DEMO{yearStart.Year}{seed.Section}";
            var student = await db.Students.SingleOrDefaultAsync(x => x.Code == studentCode);
            if (student is null)
            {
                student = new Student { Code = studentCode, FullName = seed.ChildName,
                    DateOfBirth = year.StartsOn.AddMonths(-seed.MonthsAtStart), Sex = seed.Sex };
                db.Students.Add(student);
                await db.SaveChangesAsync();
                db.GuardianStudents.Add(new GuardianStudent { StudentId = student.Id, GuardianUserId = seed.Guardian.Id,
                    Relationship = "Phụ huynh demo", CanPickUp = true });
                db.StudentPlacements.Add(new StudentPlacement { StudentId = student.Id, ClassroomId = room.Id,
                    StartsOn = year.StartsOn, EndsOn = year.EndsOn, ApprovedById = manager.Id });
            }
            studentsBySection[seed.Section] = student;

            var candidate = $"Bé Hồ Sơ {seed.Section} Demo";
            if (!await db.EnrollmentApplications.AnyAsync(x => x.SchoolYearId == year.Id &&
                    x.GuardianUserId == seed.Guardian.Id && x.ChildName == candidate))
                db.EnrollmentApplications.Add(new EnrollmentApplication
                {
                    SchoolYearId = year.Id, SubmittedById = seed.Guardian.Id, GuardianUserId = seed.Guardian.Id,
                    ChildName = candidate, DateOfBirth = year.StartsOn.AddMonths(-seed.MonthsAtStart), Sex = seed.Sex,
                    Channel = AdmissionChannel.Online, Status = AdmissionStatus.Submitted, SubmittedAtUtc = attendance.UtcNow
                });
            var channel = $"{yearStart.Year}-{seed.Section}";
            if (!await db.CameraDevices.AnyAsync(x => x.RecorderKey == "G10-DEMO-SIM" && x.ChannelKey == channel))
                db.CameraDevices.Add(new CameraDevice { ClassroomId = room.Id, Name = $"Camera {room.Name}",
                    RecorderKey = "G10-DEMO-SIM", ChannelKey = channel, RetentionDays = 30, IsActive = true });
            await db.SaveChangesAsync();
        }

        foreach (var group in groups.Values.Where(x => definitions.Any(d => d.Item1 == x.Code)))
        {
            if (!await db.FeeSchedules.AnyAsync(x => x.AgeGroupId == group.Id && x.EffectiveFromMonth == yearStart))
                db.FeeSchedules.Add(new FeeSchedule { AgeGroupId = group.Id, EffectiveFromMonth = yearStart,
                    TuitionAmount = 1000000, DailyMealAmount = 30000 });
        }
        await db.SaveChangesAsync();
        return new SeededSchoolContext(healthStaff.Id, year, groups, studentsBySection["A"], studentsBySection["B"]);
    }

    private static async Task SeedCareDemo(
        IServiceProvider services, KmsDbContext db, AttendanceScope attendance, SeededSchoolContext ctx)
    {
        var whoSeeder = services.GetRequiredService<WhoGrowthSeeder>();
        var health = services.GetRequiredService<HealthService>();
        await whoSeeder.SeedAsync();

        var today = attendance.Today;
        var healthStaffId = ctx.HealthStaffId;
        var studentA = ctx.StudentA; // Mầm A (36 tháng tại đầu năm học — WHO-2006)
        var studentB = ctx.StudentB; // Lá B (60 tháng tại đầu năm học — chuyển tiếp WHO-2006 -> WHO-2007 ở 61 tháng)

        // 1. Dị ứng mẫu (tái sử dụng cho kiểm tra thực đơn Issue #13)
        await EnsureAllergy(db, health, healthStaffId, studentA.Id, "Đậu phộng",
            "Tránh tuyệt đối đậu phộng và dầu đậu phộng trong thực đơn; báo ngay y tế nếu nổi mẩn.");
        await EnsureAllergy(db, health, healthStaffId, studentA.Id, "Tôm biển",
            "Không dùng tôm/tép biển trong món mặn và món canh của trẻ.");
        await EnsureAllergy(db, health, healthStaffId, studentB.Id, "Sữa bò",
            "Thay thế bằng sữa hạt hoặc sữa không chứa đạm sữa bò trong bữa phụ.");

        // 2. Tiêm chủng mẫu
        await EnsureVaccination(db, health, healthStaffId, studentA.Id, "Sởi - Quai bị - Rubella (MMR)", 1,
            ClampDate(studentA.DateOfBirth.AddMonths(12), studentA.DateOfBirth, today));
        await EnsureVaccination(db, health, healthStaffId, studentA.Id, "Viêm não Nhật Bản", 2,
            ClampDate(studentA.DateOfBirth.AddMonths(18), studentA.DateOfBirth, today));
        await EnsureVaccination(db, health, healthStaffId, studentB.Id, "Bạch hầu - Ho gà - Uốn ván (DPT)", 4,
            ClampDate(studentB.DateOfBirth.AddMonths(48), studentB.DateOfBirth, today));

        // 3. Lần khám sức khỏe mẫu
        var examDateA = ClampDate(ctx.Year.StartsOn.AddDays(10), studentA.DateOfBirth, today);
        await EnsureHealthRecord(db, health, healthStaffId, studentA.Id, examDateA,
            "Khám sức khỏe đầu năm học: tim phổi ổn định, răng miệng tốt, lưu ý tiền sử dị ứng đậu phộng và tôm biển.");

        var month60DateB = ClampDate(studentB.DateOfBirth.AddMonths(60), studentB.DateOfBirth, today);
        await EnsureHealthRecord(db, health, healthStaffId, studentB.Id, month60DateB,
            "Khám sức khỏe định kỳ mốc 5 tuổi (60 tháng): thể lực đạt chuẩn, chuyển theo dõi sang bộ WHO-2007 từ mốc 61 tháng.");

        // 4. Các lần đo tăng trưởng mẫu (bình thường, cảnh báo Z-score và mốc chuyển tiếp 60–61 tháng)
        var anNormalDate = ClampDate(today.AddDays(-60), studentA.DateOfBirth, today);
        var anAlertDate = ClampDate(today.AddDays(-7), studentA.DateOfBirth, today);
        if (anAlertDate == anNormalDate && anNormalDate > studentA.DateOfBirth)
            anNormalDate = anNormalDate.AddDays(-1);

        // Bé An — lần đo bình thường theo WHO-2006
        await EnsureGrowth(db, health, healthStaffId, studentA.Id, anNormalDate, 14.0m, 95.5m, StatureMethod.StandingHeight);
        // Bé An — lần đo có cảnh báo nhẹ cân / gầy còm theo WHO-2006 (tạo cảnh báo chờ nhân viên y tế xác minh)
        await EnsureGrowth(db, health, healthStaffId, studentA.Id, anAlertDate, 10.2m, 96.5m, StatureMethod.StandingHeight);

        // Bé Bình — đúng mốc 60 tháng 0 ngày (WHO-2006: WFA, HFA, WFH — bình thường)
        await EnsureGrowth(db, health, healthStaffId, studentB.Id, month60DateB, 18.4m, 110.0m, StatureMethod.StandingHeight);

        // Bé Bình — đúng mốc 61 tháng 0 ngày (WHO-2007: WFA, HFA, BMI-for-Age thay WFH; có cảnh báo thừa cân/béo phì)
        var month61DateB = studentB.DateOfBirth.AddMonths(61);
        if (month61DateB <= today)
        {
            await EnsureGrowth(db, health, healthStaffId, studentB.Id, month61DateB, 24.8m, 110.8m, StatureMethod.StandingHeight);
        }
    }

    private static DateOnly ClampDate(DateOnly candidate, DateOnly min, DateOnly max) =>
        candidate < min ? min : candidate > max ? max : candidate;

    private static async Task EnsureAllergy(
        KmsDbContext db, HealthService health, long actor, long studentId, string allergen, string instructions)
    {
        if (!await db.StudentAllergies.AnyAsync(x => x.StudentId == studentId && x.Allergen == allergen))
            await health.AddAllergy(actor, studentId, allergen, instructions);
    }

    private static async Task EnsureVaccination(
        KmsDbContext db, HealthService health, long actor, long studentId, string vaccine, int dose, DateOnly givenOn)
    {
        if (!await db.VaccinationRecords.AnyAsync(x => x.StudentId == studentId && x.Vaccine == vaccine && x.DoseNumber == dose))
            await health.AddVaccination(actor, studentId, vaccine, dose, givenOn);
    }

    private static async Task EnsureHealthRecord(
        KmsDbContext db, HealthService health, long actor, long studentId, DateOnly examinedOn, string notes)
    {
        if (!await db.HealthRecords.AnyAsync(x => x.StudentId == studentId && x.ExaminedOn == examinedOn))
            await health.AddHealthRecord(actor, studentId, examinedOn, notes);
    }

    private static async Task EnsureGrowth(
        KmsDbContext db, HealthService health, long actor, long studentId, DateOnly measuredOn,
        decimal weightKg, decimal statureCm, StatureMethod method)
    {
        if (!await db.GrowthRecords.AnyAsync(x => x.StudentId == studentId && x.MeasuredOn == measuredOn))
            await health.RecordGrowth(actor, studentId, measuredOn, weightKg, statureCm, method);
    }

    private static async Task SeedNutritionDemo(
        IServiceProvider services, KmsDbContext db, AttendanceScope attendance, SeededSchoolContext ctx)
    {
        var nutrition = services.GetRequiredService<NutritionService>();
        var menus = services.GetRequiredService<MenuPlanningService>();
        var healthStaffId = ctx.HealthStaffId;
        var today = attendance.Today;
        var daysSinceMonday = ((int)today.DayOfWeek + 6) % 7;
        var currentMonday = today.AddDays(-daysSinceMonday);
        var tuesday = currentMonday.AddDays(1);

        // 1. 12 nguyên liệu phổ biến kèm khai báo dị nguyên chuẩn hóa & tồn kho ban đầu (idempotent theo tên nguyên liệu)
        var ingredientDefs = new (string Name, decimal Kcal, decimal P, decimal L, decimal G, string DeclaredAllergens, decimal InitialStockGrams)[]
        {
            ("Gạo tẻ", 350m, 8.0m, 1.0m, 77.0m, AllergenCatalog.NoneToken, 20000m),
            ("Thịt thăn heo", 143m, 21.0m, 6.5m, 0.0m, AllergenCatalog.NoneToken, 8000m),
            ("Thịt ức gà", 165m, 23.0m, 8.0m, 0.0m, AllergenCatalog.NoneToken, 6000m),
            ("Tôm biển tươi", 90m, 19.0m, 1.5m, 0.0m, "SHELLFISH", 3000m),
            ("Trứng gà", 155m, 13.0m, 11.0m, 1.0m, "EGG", 4000m),
            ("Sữa bò tươi", 62m, 3.2m, 3.5m, 4.5m, "COW_MILK", 12000m),
            ("Dầu ăn thực vật", 900m, 0.0m, 100.0m, 0.0m, AllergenCatalog.NoneToken, 4000m),
            ("Dầu đậu phộng", 884m, 0.0m, 98.0m, 0.0m, "PEANUT", 1500m),
            ("Bí đỏ", 26m, 1.0m, 0.1m, 5.5m, AllergenCatalog.NoneToken, 5000m),
            ("Cà rốt", 41m, 1.0m, 0.2m, 8.8m, AllergenCatalog.NoneToken, 4000m),
            ("Rau cải ngọt", 18m, 2.0m, 0.2m, 2.0m, AllergenCatalog.NoneToken, 4000m),
            ("Chuối chín", 89m, 1.1m, 0.3m, 20.5m, AllergenCatalog.NoneToken, 5000m)
        };

        var ingMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in ingredientDefs)
        {
            var existing = await db.Ingredients.AsNoTracking().SingleOrDefaultAsync(x => x.Name == def.Name);
            long ingId;
            if (existing is null)
            {
                var created = await nutrition.CreateIngredientAsync(
                    healthStaffId, def.Name, def.Kcal, def.P, def.L, def.G, def.DeclaredAllergens);
                ingId = created.Id;
            }
            else
            {
                ingId = existing.Id;
                if (string.IsNullOrWhiteSpace(existing.DeclaredAllergens))
                {
                    await nutrition.UpdateIngredientAsync(
                        healthStaffId, existing.Id, existing.Name,
                        existing.EnergyKcalPer100G, existing.ProteinGramsPer100G,
                        existing.FatGramsPer100G, existing.CarbohydrateGramsPer100G,
                        def.DeclaredAllergens);
                }
            }
            ingMap[def.Name] = ingId;

            if (!await db.IngredientMovements.AsNoTracking().AnyAsync(x => x.IngredientId == ingId))
            {
                await nutrition.RecordIngredientMovementAsync(
                    healthStaffId, ingId, def.InitialStockGrams, "Nhập tồn kho đầu kỳ demo");
            }
        }

        // 2. Định mức dinh dưỡng (nutrition_targets) cho TẤT CẢ 5 nhóm tuổi trong DB
        var targetDefs = new (string Code, int MinKcal, int MaxKcal, decimal MinP, decimal MaxP, decimal MinL, decimal MaxL, decimal MinG, decimal MaxG)[]
        {
            ("GNHATRE", 550, 650, 13m, 20m, 30m, 40m, 45m, 55m),
            ("GNHO",    600, 700, 13m, 20m, 30m, 40m, 45m, 55m),
            ("GMAM",    615, 726, 13m, 20m, 25m, 35m, 50m, 60m),
            ("GCHOI",   650, 760, 13m, 20m, 25m, 35m, 50m, 60m),
            ("GLA",     680, 800, 13m, 20m, 25m, 35m, 50m, 60m)
        };

        var targetEffective = ctx.Year.StartsOn <= currentMonday ? ctx.Year.StartsOn : currentMonday;
        foreach (var t in targetDefs)
        {
            if (!ctx.AgeGroups.TryGetValue(t.Code, out var group))
                continue;
            if (!await db.NutritionTargets.AsNoTracking().AnyAsync(x => x.AgeGroupId == group.Id && x.EffectiveFrom == targetEffective))
            {
                await nutrition.UpsertNutritionTargetAsync(
                    healthStaffId, group.Id, targetEffective,
                    t.MinKcal, t.MaxKcal, t.MinP, t.MaxP, t.MinL, t.MaxL, t.MinG, t.MaxG);
            }
        }

        // 3. Một thực đơn tuần mẫu đã công bố cho MỖI nhóm tuổi (Thứ 2 đạt chuẩn InRange, Thứ 3 ngoài ngưỡng + trùng dị ứng)
        PortionIngredientInput Ing(string name, decimal grams) => new(ingMap[name], grams);

        await EnsureWeeklyMenuDemo(db, menus, healthStaffId, ctx.AgeGroups["GNHATRE"].Id, currentMonday,
        [
            (currentMonday, MealSlot.Breakfast, "Cháo thịt heo bí đỏ", [Ing("Gạo tẻ", 40), Ing("Thịt thăn heo", 35), Ing("Bí đỏ", 30), Ing("Dầu ăn thực vật", 8)]),
            (currentMonday, MealSlot.Lunch, "Cháo ức gà cà rốt", [Ing("Gạo tẻ", 45), Ing("Thịt ức gà", 35), Ing("Cà rốt", 30), Ing("Dầu ăn thực vật", 8)]),
            (currentMonday, MealSlot.AfternoonSnack, "Sữa tươi & chuối nghiền", [Ing("Sữa bò tươi", 80), Ing("Chuối chín", 30)]),
            (tuesday, MealSlot.Breakfast, "Cháo trắng bí đỏ (thiếu năng lượng)", [Ing("Gạo tẻ", 45), Ing("Bí đỏ", 30)]),
            (tuesday, MealSlot.Lunch, "Cháo tôm biển rau cải", [Ing("Gạo tẻ", 45), Ing("Tôm biển tươi", 25), Ing("Rau cải ngọt", 25)]),
            (tuesday, MealSlot.AfternoonSnack, "Chuối chín", [Ing("Chuối chín", 60)])
        ]);

        await EnsureWeeklyMenuDemo(db, menus, healthStaffId, ctx.AgeGroups["GNHO"].Id, currentMonday,
        [
            (currentMonday, MealSlot.Breakfast, "Cháo thịt heo cà rốt", [Ing("Gạo tẻ", 45), Ing("Thịt thăn heo", 35), Ing("Cà rốt", 30), Ing("Dầu ăn thực vật", 8)]),
            (currentMonday, MealSlot.Lunch, "Cơm nát ức gà bí đỏ", [Ing("Gạo tẻ", 45), Ing("Thịt ức gà", 40), Ing("Bí đỏ", 35), Ing("Dầu ăn thực vật", 8)]),
            (currentMonday, MealSlot.AfternoonSnack, "Sữa tươi & chuối chín", [Ing("Sữa bò tươi", 100), Ing("Chuối chín", 30)]),
            (tuesday, MealSlot.Breakfast, "Cháo trứng rau cải (thiếu năng lượng)", [Ing("Gạo tẻ", 45), Ing("Trứng gà", 30), Ing("Rau cải ngọt", 30)]),
            (tuesday, MealSlot.Lunch, "Cơm nát tôm bí đỏ", [Ing("Gạo tẻ", 45), Ing("Tôm biển tươi", 30), Ing("Bí đỏ", 30)]),
            (tuesday, MealSlot.AfternoonSnack, "Chuối chín", [Ing("Chuối chín", 60)])
        ]);

        // GMAM (Lớp Mầm A - Bé An dị ứng Đậu phộng & Tôm biển)
        await EnsureWeeklyMenuDemo(db, menus, healthStaffId, ctx.AgeGroups["GMAM"].Id, currentMonday,
        [
            (currentMonday, MealSlot.Breakfast, "Cháo thịt heo rau cải", [Ing("Gạo tẻ", 45), Ing("Thịt thăn heo", 35), Ing("Rau cải ngọt", 30), Ing("Dầu ăn thực vật", 6)]),
            (currentMonday, MealSlot.Lunch, "Cơm ức gà kho cà rốt", [Ing("Gạo tẻ", 55), Ing("Thịt ức gà", 40), Ing("Cà rốt", 35), Ing("Dầu ăn thực vật", 6)]),
            (currentMonday, MealSlot.AfternoonSnack, "Sữa tươi & chuối chín", [Ing("Sữa bò tươi", 100), Ing("Chuối chín", 40)]),
            (tuesday, MealSlot.Breakfast, "Cháo tôm biển dầu đậu phộng", [Ing("Gạo tẻ", 55), Ing("Tôm biển tươi", 40), Ing("Dầu đậu phộng", 15)]),
            (tuesday, MealSlot.Lunch, "Cơm trứng chiên dầu đậu phộng & canh bí đỏ", [Ing("Gạo tẻ", 65), Ing("Trứng gà", 60), Ing("Bí đỏ", 40), Ing("Dầu đậu phộng", 18)]),
            (tuesday, MealSlot.AfternoonSnack, "Sữa tươi & chuối chín", [Ing("Sữa bò tươi", 120), Ing("Chuối chín", 50)])
        ]);

        await EnsureWeeklyMenuDemo(db, menus, healthStaffId, ctx.AgeGroups["GCHOI"].Id, currentMonday,
        [
            (currentMonday, MealSlot.Breakfast, "Cháo thịt heo bí đỏ", [Ing("Gạo tẻ", 50), Ing("Thịt thăn heo", 35), Ing("Bí đỏ", 35), Ing("Dầu ăn thực vật", 6)]),
            (currentMonday, MealSlot.Lunch, "Cơm ức gà kho cà rốt", [Ing("Gạo tẻ", 60), Ing("Thịt ức gà", 45), Ing("Cà rốt", 35), Ing("Dầu ăn thực vật", 6)]),
            (currentMonday, MealSlot.AfternoonSnack, "Sữa tươi & chuối chín", [Ing("Sữa bò tươi", 100), Ing("Chuối chín", 45)]),
            (tuesday, MealSlot.Breakfast, "Cháo thịt heo rau cải (thiếu năng lượng)", [Ing("Gạo tẻ", 45), Ing("Thịt thăn heo", 30), Ing("Rau cải ngọt", 30)]),
            (tuesday, MealSlot.Lunch, "Cơm tôm biển canh bí đỏ", [Ing("Gạo tẻ", 55), Ing("Tôm biển tươi", 35), Ing("Bí đỏ", 35)]),
            (tuesday, MealSlot.AfternoonSnack, "Chuối chín", [Ing("Chuối chín", 60)])
        ]);

        // GLA (Lớp Lá B - Bé Bình dị ứng Sữa bò)
        await EnsureWeeklyMenuDemo(db, menus, healthStaffId, ctx.AgeGroups["GLA"].Id, currentMonday,
        [
            (currentMonday, MealSlot.Breakfast, "Cháo thịt heo bí đỏ", [Ing("Gạo tẻ", 50), Ing("Thịt thăn heo", 40), Ing("Bí đỏ", 40), Ing("Dầu ăn thực vật", 7)]),
            (currentMonday, MealSlot.Lunch, "Cơm ức gà cà rốt & canh rau cải", [Ing("Gạo tẻ", 60), Ing("Thịt ức gà", 45), Ing("Cà rốt", 40), Ing("Rau cải ngọt", 30), Ing("Dầu ăn thực vật", 7)]),
            (currentMonday, MealSlot.AfternoonSnack, "Trứng gà luộc & chuối chín", [Ing("Trứng gà", 40), Ing("Chuối chín", 60)]),
            (tuesday, MealSlot.Breakfast, "Cháo trứng sữa bò tươi", [Ing("Gạo tẻ", 55), Ing("Trứng gà", 55), Ing("Sữa bò tươi", 150), Ing("Dầu ăn thực vật", 12)]),
            (tuesday, MealSlot.Lunch, "Cơm thịt heo chiên & canh cà rốt", [Ing("Gạo tẻ", 70), Ing("Thịt thăn heo", 60), Ing("Cà rốt", 40), Ing("Dầu ăn thực vật", 15)]),
            (tuesday, MealSlot.AfternoonSnack, "Sữa bò tươi & chuối chín", [Ing("Sữa bò tươi", 150), Ing("Chuối chín", 60)])
        ]);
    }

    private static async Task EnsureWeeklyMenuDemo(
        KmsDbContext db,
        MenuPlanningService menus,
        long actor,
        long ageGroupId,
        DateOnly weekStartsOn,
        (DateOnly ServesOn, MealSlot Slot, string DishName, PortionIngredientInput[] Ingredients)[] portions)
    {
        var existing = await db.WeeklyMenus.AsNoTracking()
            .SingleOrDefaultAsync(x => x.AgeGroupId == ageGroupId && x.WeekStartsOn == weekStartsOn);
        long menuId;
        if (existing is null)
        {
            var created = await menus.CreateWeeklyMenuAsync(actor, ageGroupId, weekStartsOn);
            menuId = created.Id;
        }
        else
        {
            menuId = existing.Id;
        }

        if (!await db.MenuPortions.AsNoTracking().AnyAsync(x => x.WeeklyMenuId == menuId))
        {
            foreach (var p in portions)
                await menus.AddPortionAsync(actor, menuId, p.ServesOn, p.Slot, p.DishName, p.Ingredients);
        }

        var isPublished = await db.WeeklyMenus.AsNoTracking()
            .Where(x => x.Id == menuId)
            .Select(x => x.PublishedAtUtc != null)
            .SingleAsync();
        if (!isPublished)
            await menus.SetPublishStatusAsync(actor, menuId, publish: true);
    }

    private static async Task Assign(KmsDbContext db, long room, long staff, SchoolYear year, ClassStaffRole role)
    {
        if (!await db.ClassAssignments.AnyAsync(x => x.ClassroomId == room && x.StaffUserId == staff && x.StartsOn == year.StartsOn))
            db.ClassAssignments.Add(new ClassAssignment { ClassroomId = room, StaffUserId = staff,
                StartsOn = year.StartsOn, EndsOn = year.EndsOn, Role = role });
    }

    private sealed record SeededSchoolContext(
        long HealthStaffId, SchoolYear Year, Dictionary<string, AgeGroup> AgeGroups, Student StudentA, Student StudentB);

    private sealed record DemoClass(string Section, string RoomName, string AgeGroup, int Capacity, int MonthsAtStart,
        ChildSex Sex, string ChildName, KmsUser Teacher, KmsUser Guardian);
}
