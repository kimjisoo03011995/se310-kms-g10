using Kms.Web.Attendance;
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
                await Seed(serviceScope.ServiceProvider, config, db, attendance, password);
                await tx.CommitAsync();
                Console.WriteLine("G10 demo data ready: g10-bgh, g10-gv-a, g10-gv-b, g10-baomau, g10-ph-a, g10-ph-b, g10-don-ho, g10-ketoan, g10-camera.");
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

    private static async Task Seed(IServiceProvider services, IConfiguration config, KmsDbContext db,
        AttendanceScope attendance, string password)
    {
        await SchoolSetup.EnsureRoles(services, config);
        var accounts = services.GetRequiredService<UserManager<KmsUser>>();
        var manager = await SchoolSetup.EnsureAccount(accounts, "g10-bgh", password, "Ban giám hiệu Demo",
            SchoolSetup.Management(config), config["Camera:ManagementRole"] ?? "SchoolManagement");
        var teacherA = await SchoolSetup.EnsureAccount(accounts, "g10-gv-a", password, "Giáo viên lớp A Demo", SchoolSetup.Teacher);
        var teacherB = await SchoolSetup.EnsureAccount(accounts, "g10-gv-b", password, "Giáo viên lớp B Demo", SchoolSetup.Teacher);
        var caregiver = await SchoolSetup.EnsureAccount(accounts, "g10-baomau", password, "Bảo mẫu Demo", SchoolSetup.Caregiver);
        var familyA = await SchoolSetup.EnsureAccount(accounts, "g10-ph-a", password, "Phụ huynh lớp A Demo", SchoolSetup.Guardian);
        var familyB = await SchoolSetup.EnsureAccount(accounts, "g10-ph-b", password, "Phụ huynh lớp B Demo", SchoolSetup.Guardian);
        await SchoolSetup.EnsureAccount(accounts, "g10-don-ho", password, "Người đón hộ Demo");
        await SchoolSetup.EnsureAccount(accounts, "g10-ketoan", password, "Kế toán Demo", SchoolSetup.Accountant);
        await SchoolSetup.EnsureAccount(accounts, "g10-camera", password, "Kỹ thuật camera Demo",
            config["Camera:TechnicianRole"] ?? "CameraTechnician");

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
    }

    private static async Task Assign(KmsDbContext db, long room, long staff, SchoolYear year, ClassStaffRole role)
    {
        if (!await db.ClassAssignments.AnyAsync(x => x.ClassroomId == room && x.StaffUserId == staff && x.StartsOn == year.StartsOn))
            db.ClassAssignments.Add(new ClassAssignment { ClassroomId = room, StaffUserId = staff,
                StartsOn = year.StartsOn, EndsOn = year.EndsOn, Role = role });
    }

    private sealed record DemoClass(string Section, string RoomName, string AgeGroup, int Capacity, int MonthsAtStart,
        ChildSex Sex, string ChildName, KmsUser Teacher, KmsUser Guardian);
}
