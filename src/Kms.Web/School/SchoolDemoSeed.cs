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
        return new SeededSchoolContext(healthStaff.Id, year, studentsBySection["A"], studentsBySection["B"]);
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

    private static async Task Assign(KmsDbContext db, long room, long staff, SchoolYear year, ClassStaffRole role)
    {
        if (!await db.ClassAssignments.AnyAsync(x => x.ClassroomId == room && x.StaffUserId == staff && x.StartsOn == year.StartsOn))
            db.ClassAssignments.Add(new ClassAssignment { ClassroomId = room, StaffUserId = staff,
                StartsOn = year.StartsOn, EndsOn = year.EndsOn, Role = role });
    }

    private sealed record SeededSchoolContext(long HealthStaffId, SchoolYear Year, Student StudentA, Student StudentB);

    private sealed record DemoClass(string Section, string RoomName, string AgeGroup, int Capacity, int MonthsAtStart,
        ChildSex Sex, string ChildName, KmsUser Teacher, KmsUser Guardian);
}
