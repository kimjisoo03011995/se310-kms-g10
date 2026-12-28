using System.Security.Cryptography;
using Kms.Web.Camera;
using Kms.Web.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;

var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Kms")
    ?? throw new InvalidOperationException("Configure ConnectionStrings__Kms for a disposable test database.");
var options = new DbContextOptionsBuilder<KmsDbContext>().UseMySQL(connection).Options;
await using var db = new KmsDbContext(options);
if (!db.Database.GetDbConnection().Database.EndsWith("_ci", StringComparison.Ordinal))
    throw new InvalidOperationException("This smoke test requires a disposable database ending in _ci.");

var day = new DateOnly(2026, 12, 20);
var clock = new TestClock(CameraScope.UtcAt(day, new TimeOnly(16, 30)));
var config = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Camera:SimulatedClipSeconds"] = "2",
        ["Camera:SchoolName"] = "Truong Mam Non KMS G10"
    })
    .Build();

var folder = Directory.CreateTempSubdirectory("kms-camera-");
try
{
    var host = new TestEnvironment(folder.FullName);
    var scope = new CameraScope(db, clock, config);
    var adapter = new SimulatedNvrAdapter(config, NullLogger<SimulatedNvrAdapter>.Instance);
    var service = new CameraService(db, scope, adapter, host);

    var principal = User("cam-principal");
    var technician = User("cam-tech");
    var teacher = User("cam-teacher");
    var guardian = User("cam-guardian");
    var outsider = User("cam-outsider");

    var mgmtRole = await EnsureRole("SchoolManagement");
    var techRole = await EnsureRole("CameraTechnician");
    var teacherRole = await EnsureRole("Teacher");
    var schoolYear = new SchoolYear { Code = "CAM-SMOKE-26", StartsOn = day.AddDays(-90), EndsOn = day.AddDays(90) };
    var ageGroup = new AgeGroup { Code = "CAM-M", Name = "Mầm thử", MinimumCompletedMonths = 36, MaximumCompletedMonths = 47, CapacityLimit = 25 };
    db.AddRange(principal, technician, teacher, guardian, outsider, schoolYear, ageGroup);
    await Flush();

    db.UserRoles.Add(new IdentityUserRole<long> { RoleId = mgmtRole.Id, UserId = principal.Id });
    db.UserRoles.Add(new IdentityUserRole<long> { RoleId = techRole.Id, UserId = technician.Id });
    db.UserRoles.Add(new IdentityUserRole<long> { RoleId = teacherRole.Id, UserId = teacher.Id });
    db.UserRoles.Add(new IdentityUserRole<long> { RoleId = teacherRole.Id, UserId = outsider.Id });
    var room = new Classroom { SchoolYearId = schoolYear.Id, AgeGroupId = ageGroup.Id, Code = "LNT01", Name = "Nhà trẻ 01", Capacity = 20 };
    var otherRoom = new Classroom { SchoolYearId = schoolYear.Id, AgeGroupId = ageGroup.Id, Code = "LNT02", Name = "Nhà trẻ 02", Capacity = 20 };
    var child = new Student { Code = "HS2026NT0001", FullName = "Bé Camera Thử", DateOfBirth = day.AddYears(-3), Sex = ChildSex.Female };
    db.AddRange(room, otherRoom, child);
    await Flush();

    db.ClassAssignments.Add(new ClassAssignment { ClassroomId = room.Id, StaffUserId = teacher.Id, StartsOn = day.AddDays(-40), Role = ClassStaffRole.LeadTeacher });
    db.ClassAssignments.Add(new ClassAssignment { ClassroomId = otherRoom.Id, StaffUserId = outsider.Id, StartsOn = day.AddDays(-40), Role = ClassStaffRole.LeadTeacher });
    db.StudentPlacements.Add(new StudentPlacement { StudentId = child.Id, ClassroomId = room.Id, StartsOn = day.AddDays(-40), ApprovedById = principal.Id });
    db.GuardianStudents.Add(new GuardianStudent { StudentId = child.Id, GuardianUserId = guardian.Id, Relationship = "Phụ huynh giả lập", CanPickUp = true });
    await Flush();

    // 1. Device management RBAC & setup
    await Expect(403, () => service.UpsertDevice(guardian.Id, null, room.Id, "Cam trái phép", "NVR-01", "CH-01", 30, true, default));
    var failOnceDeviceId = await service.UpsertDevice(technician.Id, null, room.Id, "Camera góc trái", "NVR-LAN-01", "CH-01-FAIL-ONCE", 30, true, default);
    var otherDeviceId = await service.UpsertDevice(principal.Id, null, otherRoom.Id, "Camera lớp khác", "NVR-LAN-01", "CH-02", 30, true, default);

    var validStart = CameraScope.UtcAt(day, new TimeOnly(10, 15));
    var validEnd = CameraScope.UtcAt(day, new TimeOnly(10, 45));

    // 2. Duration > 60 min & expired > 30 days & cross-scope checks
    await Expect(400, () => service.SubmitRequest(guardian.Id, child.Id, failOnceDeviceId,
        CameraScope.UtcAt(day, new TimeOnly(9, 0)), CameraScope.UtcAt(day, new TimeOnly(10, 1)), "Quá 60 phút", null, default));
    await Expect(400, () => service.SubmitRequest(guardian.Id, child.Id, failOnceDeviceId,
        CameraScope.UtcAt(day.AddDays(-31), new TimeOnly(10, 0)), CameraScope.UtcAt(day.AddDays(-31), new TimeOnly(10, 30)), "Quá hạn 30 ngày", null, default));
    await Expect(403, () => service.SubmitRequest(outsider.Id, child.Id, failOnceDeviceId, validStart, validEnd, "Người ngoài", null, default));
    await Expect(403, () => service.SubmitRequest(teacher.Id, child.Id, failOnceDeviceId, validStart, validEnd, null, null, default));
    await Expect(409, () => service.SubmitRequest(guardian.Id, child.Id, otherDeviceId, validStart, validEnd, "Sai lớp", null, default));

    // 3. Submit valid request with PNG evidence
    var pngBytes = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 };
    var evidenceFile = FormFileFromBytes(pngBytes, "vet-xuoc.png", "image/png");
    var (reqId, reqCode) = await service.SubmitRequest(guardian.Id, child.Id, failOnceDeviceId,
        validStart, validEnd, "Phát hiện vết trầy xước sau giờ tan học", [evidenceFile], default);
    Assert(reqCode == "CAM-REQ-LNT01-20261220-001", $"Expected CAM-REQ-LNT01-20261220-001, got {reqCode}");

    var evidenceFileId = await db.CameraEvidence.Where(x => x.CameraRequestId == reqId).Select(x => x.StoredFileId).SingleAsync();
    await Expect(403, () => service.ReadEvidence(outsider.Id, reqId, evidenceFileId, default));
    var downloadedEvidence = await service.ReadEvidence(principal.Id, reqId, evidenceFileId, default);
    Assert(File.Exists(downloadedEvidence.Path), "Evidence file exists outside wwwroot");

    // 4. Reject flow (mandatory reason + cannot re-review)
    var (rejectReqId, _) = await service.SubmitRequest(guardian.Id, child.Id, failOnceDeviceId,
        CameraScope.UtcAt(day, new TimeOnly(11, 0)), CameraScope.UtcAt(day, new TimeOnly(11, 20)), null, null, default);
    await Expect(403, () => service.RejectRequest(technician.Id, rejectReqId, "Không đủ quyền", default));
    await Expect(403, () => service.RejectRequest(principal.Id, rejectReqId, "Không đủ quyền", default));
    await Expect(400, () => service.RejectRequest(teacher.Id, rejectReqId, "   ", default));
    await service.RejectRequest(teacher.Id, rejectReqId, "Không thể cung cấp đoạn ghi hình đã chọn.", default);
    await Expect(409, () => service.ApproveRequest(teacher.Id, rejectReqId, "Duyệt lại", default));

    // 5. Approve flow -> auto enqueue export job
    await Expect(403, () => service.ApproveRequest(guardian.Id, reqId, null, default));
    await Expect(403, () => service.ApproveRequest(principal.Id, reqId, null, default));
    await Expect(403, () => service.ApproveRequest(outsider.Id, reqId, null, default));
    var jobId = await service.ApproveRequest(teacher.Id, reqId, "Đồng ý chia sẻ clip qua KMS.", default);
    var (repeatedId, repeatedCode) = await service.SubmitRequest(guardian.Id, child.Id, failOnceDeviceId,
        validStart, validEnd, "Phát hiện vết trầy xước sau giờ tan học", [evidenceFile], default);
    Assert(repeatedId == reqId && repeatedCode == reqCode, "Resubmitting an approved time range returns the original request");
    Assert(await db.CameraEvidence.CountAsync(x => x.CameraRequestId == reqId) == 1, "Resubmission creates no duplicate attachment");
    await Expect(409, () => service.ApproveRequest(teacher.Id, reqId, "Duyệt trùng", default));
    await Expect(404, () => service.ReadExportedClip(guardian.Id, reqId, default));

    // 6. Export attempt #1 fails (-FAIL-ONCE), retry by technician, attempt #2 succeeds with real FFmpeg watermark + SHA-256
    var attempt1 = await service.ProcessExportJob(jobId, default);
    Assert(attempt1 is { Status: CameraExportStatus.Failed, AttemptCount: 1 }, "First attempt should fail on -FAIL-ONCE channel");
    Assert(!string.IsNullOrWhiteSpace(attempt1!.FailureMessage), "Failure message is recorded");

    await Expect(403, () => service.RetryExportJob(guardian.Id, reqId, default));
    await service.RetryExportJob(technician.Id, reqId, default);
    var attempt2 = await service.ProcessExportJob(jobId, default);
    Assert(attempt2 is { Status: CameraExportStatus.Succeeded, AttemptCount: 2 }, $"Second attempt should succeed, got {attempt2?.Status}: {attempt2?.FailureMessage}");

    // 7. The requesting guardian can view the published clip; other accounts remain scoped.
    db.GuardianStudents.Add(new GuardianStudent { StudentId = child.Id, GuardianUserId = outsider.Id,
        Relationship = "Phụ huynh thứ hai", CanPickUp = false });
    await Flush();
    await Expect(403, () => service.ReadExportedClip(outsider.Id, reqId, default));
    var guardianClip = await service.ReadExportedClip(guardian.Id, reqId, default);
    var clip = await service.ReadExportedClip(principal.Id, reqId, default);
    Assert(guardianClip.Path == clip.Path, "The approved requester can access the exported MP4");
    Assert(await db.Notifications.AnyAsync(n => n.RecipientId == guardian.Id &&
        n.EventKey == $"camera-export:{jobId}:guardian-ready" && n.RelativeUrl == $"/camera?request={reqId}"),
        "Parent receives the authorized request link when the clip is ready");
    Assert(File.Exists(clip.Path) && new FileInfo(clip.Path).Length > 1000, "Watermarked MP4 clip exists and is non-empty");
    var storedClip = await (from job in db.CameraExportJobs
                            join sf in db.StoredFiles on job.OutputFileId equals (long?)sf.Id
                            where job.Id == jobId
                            select sf).SingleAsync();
    var actualHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(clip.Path)));
    Assert(actualHash == storedClip.Sha256, "Clip SHA-256 matches stored metadata");

    // 8. Online requests do not need appointments. Preserve existing internal cases.
    await Expect(409, () => service.ScheduleAppointment(principal.Id, reqId, clock.GetUtcNow().UtcDateTime.AddHours(2), "Phòng họp BGH", default));
    var legacyRequest = await db.CameraRequests.SingleAsync(x => x.Id == reqId);
    legacyRequest.GuardianAccessApprovedAtUtc = null;
    await Flush();
    await Expect(403, () => service.ReadExportedClip(guardian.Id, reqId, default));
    var appt1 = await service.ScheduleAppointment(principal.Id, reqId, clock.GetUtcNow().UtcDateTime.AddHours(2), "Phòng họp BGH", default);
    await service.CancelAppointment(principal.Id, appt1, default);
    _ = await service.ScheduleAppointment(principal.Id, reqId, clock.GetUtcNow().UtcDateTime.AddDays(1), "Phòng giám sát trung tâm", default);

    var pdfBytes = "%PDF-1.4\n%KMS-SIGNED-MINUTES\n"u8.ToArray();
    var minutesPdf = FormFileFromBytes(pdfBytes, "bien-ban-ky.pdf", "application/pdf");
    await service.CloseIncidentMinutes(principal.Id, reqId, "Trẻ tự vấp ngã khi chạy chơi, phụ huynh và nhà trường đã thống nhất ký biên bản.", minutesPdf, default);
    await Expect(409, () => service.CloseIncidentMinutes(principal.Id, reqId, "Đóng lần hai", null, default));
    await Expect(409, () => service.ScheduleAppointment(principal.Id, reqId, clock.GetUtcNow().UtcDateTime.AddDays(2), "Phòng họp", default));

    var minutesDoc = await service.ReadMinutesDocument(guardian.Id, reqId, default);
    Assert(File.Exists(minutesDoc.Path), "Signed minutes document is readable by authorized guardian");

    // 9. Verify audit trail and summary metrics
    var audits = await db.AuditEvents.AsNoTracking().Where(x => x.Action.StartsWith("camera.")).ToListAsync();
    Assert(audits.Any(x => x.Action == "camera.request.submit" && x.Outcome == "RejectedDuration"), "Duration violation audited");
    Assert(audits.Any(x => x.Action == "camera.request.submit" && x.Outcome == "RejectedExpired"), "Retention expiry audited");
    Assert(audits.Any(x => x.Action == "camera.clip.view" && x.Outcome == "Denied"), "Denied clip view audited");
    Assert(audits.Any(x => x.Action == "camera.clip.view" && x.Outcome == "Succeeded"), "Allowed clip view audited");
    Assert(audits.Any(x => x.Action == "camera.minutes.close" && x.Outcome == "Succeeded"), "Minutes closing audited");

    var summary = await service.GetCameraSummary(null, null, default);
    Assert(summary.Closed >= 1 && summary.Rejected >= 1 && summary.TotalRequests >= 2, "Summary metrics match smoke records");

    Console.WriteLine($"KMS camera smoke checks passed (clip {storedClip.SizeBytes} bytes, SHA-256 {storedClip.Sha256[..16]}...).");
}
finally
{
    folder.Delete(true);
}

async Task<IdentityRole<long>> EnsureRole(string name)
{
    var normalized = name.ToUpperInvariant();
    var existing = await db.Roles.SingleOrDefaultAsync(x => x.NormalizedName == normalized);
    if (existing is not null)
        return existing;
    var created = new IdentityRole<long> { Name = name, NormalizedName = normalized };
    db.Roles.Add(created);
    await db.SaveChangesAsync();
    return created;
}

KmsUser User(string name) => new()
{
    UserName = $"{name}-{Guid.NewGuid():N}",
    NormalizedUserName = $"{name}-{Guid.NewGuid():N}".ToUpperInvariant(),
    DisplayName = name
};

IFormFile FormFileFromBytes(byte[] bytes, string fileName, string contentType)
{
    var stream = new MemoryStream(bytes);
    return new FormFile(stream, 0, bytes.Length, "file", fileName)
    {
        Headers = new HeaderDictionary(),
        ContentType = contentType
    };
}

async Task Flush()
{
    await db.SaveChangesAsync();
    db.ChangeTracker.Clear();
}

static async Task Expect(int status, Func<Task> action)
{
    try
    {
        await action();
    }
    catch (CameraFailure failure) when (failure.Status == status)
    {
        return;
    }
    throw new InvalidOperationException($"Expected HTTP {status} from CameraFailure.");
}

static void Assert(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException($"Assertion failed: {message}");
}

sealed class TestClock(DateTime utc) : TimeProvider
{
    public DateTime Utc { get; set; } = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
    public override DateTimeOffset GetUtcNow() => new(Utc, TimeSpan.Zero);
}

sealed class TestEnvironment(string root) : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "Kms.Camera.Smoke";
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string WebRootPath { get; set; } = root;
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = root;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
