using Kms.Web.Attendance;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Kms")
    ?? throw new InvalidOperationException("Configure ConnectionStrings__Kms for a disposable test database.");
var options = new DbContextOptionsBuilder<KmsDbContext>().UseMySQL(connection).Options;
await using var db = new KmsDbContext(options);
if (!db.Database.GetDbConnection().Database.EndsWith("_ci", StringComparison.Ordinal))
    throw new InvalidOperationException("This smoke test requires a disposable database ending in _ci.");

var day = new DateOnly(2026, 12, 14);
var clock = new TestClock(AttendanceScope.UtcAt(day, new TimeOnly(7, 59)));
var config = new ConfigurationBuilder().Build();
var keys = new EphemeralDataProtectionProvider();
var folder = Directory.CreateTempSubdirectory("kms-attendance-");
try
{
    var host = new TestEnvironment(folder.FullName);
    var scope = new AttendanceScope(db, clock, config);
    var arrival = new ArrivalAndMeals(db, scope);
    var pickup = new Pickup(db, scope, host, keys, config);

    var (teacher, guardian, delegateUser, outsider, principal) =
        (User("teacher"), User("guardian"), User("delegate"), User("outsider"), User("principal"));
    var role = new IdentityRole<long> { Name = "SchoolManagement", NormalizedName = "SCHOOLMANAGEMENT" };
    var schoolYear = new SchoolYear { Code = "ATT-SMOKE", StartsOn = day.AddDays(-90), EndsOn = day.AddDays(90) };
    var ageGroup = new AgeGroup { Code = "ATT", Name = "Nhóm thử", MinimumCompletedMonths = 24,
        MaximumCompletedMonths = 35, CapacityLimit = 25 };
    db.AddRange(teacher, guardian, delegateUser, outsider, principal, role, schoolYear, ageGroup);
    await Flush();
    db.UserRoles.Add(new IdentityUserRole<long> { RoleId = role.Id, UserId = principal.Id });
    var room = new Classroom { SchoolYearId = schoolYear.Id, AgeGroupId = ageGroup.Id, Code = "ATT-A", Name = "Lớp A", Capacity = 20 };
    var otherRoom = new Classroom { SchoolYearId = schoolYear.Id, AgeGroupId = ageGroup.Id, Code = "ATT-B", Name = "Lớp B", Capacity = 20 };
    var present = Child("ATT-1");
    var delegated = Child("ATT-2");
    var earlyLeave = Child("ATT-3");
    var lateLeave = Child("ATT-4");
    var lateArrival = Child("ATT-5");
    db.AddRange(room, otherRoom, present, delegated, earlyLeave, lateLeave, lateArrival);
    await Flush();
    db.ClassAssignments.Add(new ClassAssignment { ClassroomId = room.Id, StaffUserId = teacher.Id,
        StartsOn = day, Role = ClassStaffRole.LeadTeacher });
    db.ClassAssignments.Add(new ClassAssignment { ClassroomId = otherRoom.Id, StaffUserId = outsider.Id,
        StartsOn = day, Role = ClassStaffRole.LeadTeacher });
    foreach (var student in new[] { present, delegated, earlyLeave, lateLeave, lateArrival })
    {
        db.StudentPlacements.Add(new StudentPlacement { StudentId = student.Id, ClassroomId = room.Id,
            StartsOn = day, ApprovedById = teacher.Id });
        db.GuardianStudents.Add(new GuardianStudent { StudentId = student.Id, GuardianUserId = guardian.Id,
            Relationship = "Phụ huynh giả lập", CanPickUp = true });
    }
    await Flush();

    var ids = (Teacher: teacher.Id, Guardian: guardian.Id, Delegate: delegateUser.Id, Outsider: outsider.Id,
        Principal: principal.Id, Room: room.Id, OtherRoom: otherRoom.Id,
        Present: present.Id, Delegated: delegated.Id, Early: earlyLeave.Id, Late: lateLeave.Id, LateArrival: lateArrival.Id);
    await Expect(403, () => arrival.CheckIn(ids.Outsider, ids.Room, ids.Present, 36.7m, default));
    var first = (await arrival.CheckIn(ids.Teacher, ids.Room, ids.Present, 36.7m, default)).Id;
    Assert((await arrival.CheckIn(ids.Teacher, ids.Room, ids.Present, 36.7m, default)).Id == first, "Check-in is idempotent");
    await arrival.CheckIn(ids.Teacher, ids.Room, ids.Delegated, 36.8m, default);
    var early = await arrival.SubmitLeave(ids.Guardian, ids.Early, day, day, "Đơn trước 08h", default);
    clock.Utc = AttendanceScope.UtcAt(day, new TimeOnly(8, 0));
    var late = await arrival.SubmitLeave(ids.Guardian, ids.Late, day, day.AddDays(1), "Đơn hai ngày lúc 08h", default);
    await Expect(403, () => arrival.ReviewLeave(ids.Outsider, ids.Room, early, true, null, default));
    await arrival.ReviewLeave(ids.Teacher, ids.Room, early, true, null, default);
    await arrival.ReviewLeave(ids.Teacher, ids.Room, late, true, null, default);
    var roster = await arrival.CloseMeals(ids.Teacher, ids.Room, day, default);
    Assert(roster == await arrival.CloseMeals(ids.Teacher, ids.Room, day, default), "Closing the same roster returns the same row");
    var entries = await arrival.ReadClosedEntries(roster, default);
    Assert(entries.Count == 5 && entries.Count(x => x.MealsServed) == 2, "Closed roster counts two present children");
    Assert(entries.Single(x => x.StudentId == ids.Early).IsRefundable, "07:59 is refundable");
    Assert(!entries.Single(x => x.StudentId == ids.Late).IsRefundable, "08:00 is not refundable that day");
    await arrival.CheckIn(ids.Teacher, ids.Room, ids.LateArrival, 36.6m, default);
    Assert(!(await arrival.ReadClosedEntries(roster, default)).Single(x => x.StudentId == ids.LateArrival).MealsServed,
        "A late check-in does not rewrite the closed roster");

    clock.Utc = AttendanceScope.UtcAt(day, new TimeOnly(15, 30));
    using var photoStream = new MemoryStream(Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jD1sAAAAASUVORK5CYII="));
    var photo = new FormFile(photoStream, 0, photoStream.Length, "photo", "fixture.png");
    await Expect(400, () => pickup.AuthorizeDelegate(ids.Guardian, ids.Delegated, day, "delegate",
        "Người đón mẫu", "0900000000", "000000000000", null, default));
    var authorization = await pickup.AuthorizeDelegate(ids.Guardian, ids.Delegated, day, "delegate",
        "Người đón mẫu", "0900000000", "000000000000", photo, default);
    Assert((await db.PickupDelegations.AsNoTracking().SingleAsync()).IdentityNumberCiphertext != "000000000000",
        "CCCD is protected before persistence");
    var gateAuthorization = await pickup.AuthorizeDelegate(ids.Guardian, ids.Delegated, day, null,
        "Người đón tại cổng", "0900000000", "000000001234", photo, default);
    var repeatedAuthorization = await pickup.AuthorizeDelegate(ids.Guardian, ids.Delegated, day, null,
        "Người đón tại cổng", "0900000000", "000000001234", photo, default);
    Assert(repeatedAuthorization == gateAuthorization, "Submitting the same gate authorization returns the original record");
    var delegationNotices = await db.Notifications.AsNoTracking()
        .Where(x => x.EventKey == $"pickup.delegated:{gateAuthorization}").ToListAsync();
    Assert(delegationNotices.Count == 1 && delegationNotices[0].RecipientId == ids.Teacher &&
           delegationNotices[0].ReadAtUtc == null, "Only the assigned teacher receives the new delegation notice");

    var earlyPickupChild = Child("ATT-GATE-EARLY");
    db.Students.Add(earlyPickupChild);
    await Flush();
    db.StudentPlacements.Add(new StudentPlacement { StudentId = earlyPickupChild.Id, ClassroomId = ids.Room,
        StartsOn = day, ApprovedById = ids.Principal });
    db.GuardianStudents.Add(new GuardianStudent { StudentId = earlyPickupChild.Id, GuardianUserId = ids.Guardian,
        Relationship = "Phụ huynh giả lập", CanPickUp = true });
    await Flush();
    var tomorrowAuthorization = await pickup.AuthorizeDelegate(ids.Guardian, earlyPickupChild.Id, day.AddDays(1), null,
        "Người đón tại cổng", "0900000000", "000000001234", photo, default);
    var earlyGateAuthorization = await pickup.AuthorizeDelegate(ids.Guardian, earlyPickupChild.Id, day, null,
        "Người đón tại cổng", "0900000000", "000000001234", photo, default);
    // Existing accountless authorizations can still carry the former 16:00 start time.
    await db.PickupDelegations.Where(x => x.Id == earlyGateAuthorization)
        .ExecuteUpdateAsync(x => x.SetProperty(row => row.ValidFromUtc, AttendanceScope.UtcAt(day, new TimeOnly(16, 0))));
    await Expect(404, () => pickup.BeginGatePickup(ids.Teacher, ids.Room, earlyGateAuthorization, default));
    await arrival.CheckIn(ids.Teacher, ids.Room, earlyPickupChild.Id, 36.6m, default);
    await Expect(409, () => pickup.BeginGatePickup(ids.Teacher, ids.Room, tomorrowAuthorization, default));
    await pickup.BeginGatePickup(ids.Teacher, ids.Room, earlyGateAuthorization, default);
    var earlyGateRequest = await db.PickupRequests.AsNoTracking().SingleAsync(x => x.PickupDelegationId == earlyGateAuthorization);
    await pickup.Review(ids.Teacher, ids.Room, earlyGateRequest.Id, true, null, default, "1234");
    Assert(await db.PickupHandovers.AnyAsync(x => x.PickupRequestId == earlyGateRequest.Id), "Gate handover before 16:00 is recorded");
    clock.Utc = AttendanceScope.UtcAt(day, new TimeOnly(16, 0));
    var oldSession = await pickup.OpenSession(ids.Teacher, ids.Room, default);
    var wrongRoom = await pickup.OpenSession(ids.Outsider, ids.OtherRoom, default);
    var qr = await pickup.OpenSession(ids.Teacher, ids.Room, default);
    await Expect(425, () => pickup.RenewSession(ids.Teacher, ids.Room, qr.SessionId, default));
    await Expect(409, () => pickup.RenewSession(ids.Teacher, ids.Room, oldSession.SessionId, default));
    await Expect(409, () => pickup.Scan(ids.Guardian, ids.Present, oldSession.Token, null, default));
    await Expect(409, () => pickup.Scan(ids.Guardian, ids.Present, wrongRoom.Token, null, default));
    await Expect(403, () => pickup.Scan(ids.Outsider, ids.Delegated, qr.Token, authorization, default));
    var direct = await pickup.Scan(ids.Guardian, ids.Present, qr.Token, null, default);
    var portrait = await pickup.Scan(ids.Delegate, ids.Delegated, qr.Token, authorization, default);
    await Expect(403, () => pickup.ReadPortrait(ids.Outsider, ids.Room, portrait, default));
    Assert(File.Exists((await pickup.ReadPortrait(ids.Teacher, ids.Room, portrait, default)).Path),
        "The assigned teacher can see the portrait.");
    await pickup.Review(ids.Teacher, ids.Room, portrait, false, "Ảnh đối chiếu không trùng", default);
    Assert(await db.SecurityAlerts.CountAsync() == 1, "Rejected match records an alarm");
    Assert(await db.Notifications.AnyAsync(x => x.RecipientId == ids.Principal && x.EventKey == $"pickup.rejected:{portrait}"),
        "Management receives a rejection alert");

    var approvals = await Task.WhenAll(ApproveOnce(), ApproveOnce());
    Assert(approvals.Count(x => x) == 1, "Exactly one concurrent pickup may succeed");
    Assert(await db.PickupHandovers.CountAsync() == 2, "Exactly one of the concurrent handovers persists alongside the early gate handover");
    Assert(await db.Notifications.CountAsync(x => x.EventKey == $"pickup.released:{direct}") == 1,
        "The release notifies the guardian exactly once");
    await Expect(403, () => pickup.BeginGatePickup(ids.Outsider, ids.Room, gateAuthorization, default));
    await pickup.BeginGatePickup(ids.Teacher, ids.Room, gateAuthorization, default);
    await pickup.BeginGatePickup(ids.Teacher, ids.Room, gateAuthorization, default);
    var gateRequest = await db.PickupRequests.AsNoTracking().SingleAsync(x => x.PickupDelegationId == gateAuthorization);
    Assert(gateRequest.PickupSessionId is null && File.Exists((await pickup.ReadPortrait(ids.Teacher, ids.Room, gateRequest.Id, default)).Path),
        "Gate pickup reuses an accountless request and shows the registered portrait");
    await Expect(400, () => pickup.Review(ids.Teacher, ids.Room, gateRequest.Id, true, null, default, "9999"));
    await pickup.Review(ids.Teacher, ids.Room, gateRequest.Id, true, null, default, "1234");
    Assert(await db.PickupHandovers.AnyAsync(x => x.PickupRequestId == gateRequest.Id), "Authorized accountless pickup is recorded");
    clock.Utc = clock.Utc.AddMinutes(6);
    await Expect(409, () => pickup.Scan(ids.Guardian, ids.Present, qr.Token, null, default));
    var renewed = await pickup.RenewSession(ids.Teacher, ids.Room, qr.SessionId, default);
    Assert(renewed.Token != qr.Token && renewed.ExpiresAtUtc == clock.Utc.AddMinutes(5),
        "An expired QR is replaced with a fresh five-minute token.");
    await Expect(409, () => pickup.RenewSession(ids.Teacher, ids.Room, qr.SessionId, default));
    await Expect(409, () => pickup.Scan(ids.Guardian, ids.LateArrival, qr.Token, null, default));
    await pickup.Scan(ids.Guardian, ids.LateArrival, renewed.Token, null, default);

    clock.Utc = AttendanceScope.UtcAt(day.AddDays(1), new TimeOnly(8, 0));
    var nextRoster = await arrival.CloseMeals(ids.Teacher, ids.Room, day.AddDays(1), default);
    Assert((await arrival.ReadClosedEntries(nextRoster, default)).Single(x => x.StudentId == ids.Late).IsRefundable,
        "The second day of a multi-day leave meets its own 08:00 cutoff");
    var days = (await arrival.GuardianLeaves(ids.Guardian, default)).Single(x => x.Id == late).Days;
    Assert(days is [{ SentAfterCutoff: true, MealStatus: "NotRefundable" },
            { SentAfterCutoff: false, MealStatus: "Refundable" }],
        "Guardian sees the cutoff and actual settlement separately for each day");
    Assert((await arrival.GuardianLeaves(ids.Outsider, default)).Count == 0,
        "Other accounts cannot see guardian leave decisions");
    db.AgeGroups.AddRange(
        new AgeGroup { Code = "ATTNHO", Name = "Nhóm dưới 24 tháng", MinimumCompletedMonths = 18,
            MaximumCompletedMonths = 23, CapacityLimit = 20 },
        new AgeGroup { Code = "ATTLA", Name = "Nhóm 60–72 tháng", MinimumCompletedMonths = 60,
            MaximumCompletedMonths = 72, CapacityLimit = 35 });
    await Flush();
    var enrollment = new EnrollmentService(db, scope, host);
    var admissionDay = scope.Today;
    await enrollment.Submit(ids.Guardian, ids.Guardian, schoolYear.Id,
        "Trẻ đủ 18 tháng", admissionDay.AddMonths(-18), ChildSex.Female, false, null, default);
    await Expect(400, () => enrollment.Submit(ids.Guardian, ids.Guardian, schoolYear.Id,
        "Trẻ thiếu một ngày", admissionDay.AddMonths(-18).AddDays(1), ChildSex.Female, false, null, default));
    var exactly24 = await enrollment.Submit(ids.Guardian, ids.Guardian, schoolYear.Id,
        "Trẻ đủ 24 tháng", admissionDay.AddMonths(-24), ChildSex.Female, false, null, default);
    await enrollment.Review(ids.Principal, exactly24.Id, ids.Room, true, null, default);
    Assert(await db.Students.AnyAsync(x => x.EnrollmentApplicationId == exactly24.Id),
        "At 24 months a child can be placed in the 24–35 month group.");
    await enrollment.Submit(ids.Guardian, ids.Guardian, schoolYear.Id,
        "Trẻ tròn 6 tuổi", admissionDay.AddYears(-6), ChildSex.Male, false, null, default);
    await Expect(400, () => enrollment.Submit(ids.Guardian, ids.Guardian, schoolYear.Id,
        "Trẻ hơn 6 tuổi một ngày", admissionDay.AddYears(-6).AddDays(-1), ChildSex.Male, false, null, default));
    Console.WriteLine("Attendance, meal snapshot, authorized pickup and admission age bounds passed.");

    async Task<bool> ApproveOnce()
    {
        await using var independentDb = new KmsDbContext(options);
        var independentPickup = new Pickup(independentDb, new AttendanceScope(independentDb, clock, config), host, keys, config);
        try
        {
            await independentPickup.Review(ids.Teacher, ids.Room, direct, true, null, default);
            return true;
        }
        catch (AttendanceFailure e) when (e.Status == 409)
        {
            return false;
        }
    }
}
finally
{
    folder.Delete(recursive: true);
}

async Task Flush()
{
    await db.SaveChangesAsync();
    db.ChangeTracker.Clear();
}

KmsUser User(string name) => new() { UserName = name, NormalizedUserName = name.ToUpperInvariant(), DisplayName = name };
Student Child(string code) => new() { Code = code, FullName = code, DateOfBirth = day.AddYears(-3), Sex = ChildSex.Female };

static void Assert(bool condition, string statement)
{
    if (!condition) throw new InvalidOperationException(statement);
}

static async Task Expect(int status, Func<Task> operation)
{
    try { await operation(); }
    catch (AttendanceFailure e) when (e.Status == status) { return; }
    throw new InvalidOperationException($"Expected domain status {status}.");
}

sealed class TestClock(DateTime start) : TimeProvider
{
    public DateTime Utc { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => new(Utc);
}

sealed class TestEnvironment(string root) : IWebHostEnvironment
{
    public string ContentRootPath { get; set; } = root;
    public string ApplicationName { get; set; } = "Kms.Attendance.Smoke";
    public string EnvironmentName { get; set; } = "Testing";
    public string WebRootPath { get; set; } = root;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
}
