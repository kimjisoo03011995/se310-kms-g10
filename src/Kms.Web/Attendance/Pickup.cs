using System.Security.Cryptography;
using System.Text;
using Kms.Web.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Attendance;

public sealed record PickupQr(long SessionId, string Token, DateTime ExpiresAtUtc);

public sealed class Pickup(
    KmsDbContext db, AttendanceScope scope, IWebHostEnvironment environment,
    IDataProtectionProvider dataProtection, IConfiguration configuration)
{
    private const int MaxPhotoBytes = 2 * 1024 * 1024;
    internal const int MaxDelegationDaysAhead = 31;
    private static readonly TimeSpan ScanReviewWindow = TimeSpan.FromMinutes(10);
    private readonly string photoDirectory = Path.Combine(environment.ContentRootPath, "App_Data", "pickup-photos");

    public Task<PickupQr> OpenSession(long actor, long classroom, CancellationToken ct) =>
        CreateSession(actor, classroom, null, ct);

    public Task<PickupQr> RenewSession(long actor, long classroom, long previousId, CancellationToken ct) =>
        CreateSession(actor, classroom, previousId, ct);

    private async Task<PickupQr> CreateSession(long actor, long classroom, long? previousId, CancellationToken ct)
    {
        await using var tx = await scope.LockClass(classroom, ct);
        var now = scope.UtcNow;
        var day = AttendanceScope.LocalDate(now);
        await scope.RequireTeacher(actor, classroom, day, ct);
        var sessions = db.PickupSessions.Where(x => x.ClassroomId == classroom && x.SchoolDate == day);
        if (previousId is not null)
        {
            var latest = await sessions.AsNoTracking().OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            if (latest is null || latest.Id != previousId || latest.OpenedById != actor || latest.ClosedAtUtc != null)
                throw new AttendanceFailure(409, "Phiên QR trên màn hình này đã kết thúc. Hãy tạo mã mới nếu cần.");
            if (latest.ExpiresAtUtc > now)
                throw new AttendanceFailure(425, "Mã QR hiện tại vẫn còn hiệu lực.");
        }
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var expiry = now.AddMinutes(5);
        await sessions.Where(x => x.ClosedAtUtc == null && x.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ClosedAtUtc, now), ct);
        var session = new PickupSession
        {
            ClassroomId = classroom, SchoolDate = day, OpenedById = actor,
            TokenHash = HashToken(token), OpenedAtUtc = now, ExpiresAtUtc = expiry
        };
        db.PickupSessions.Add(session);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new PickupQr(session.Id, token, expiry);
    }

    public async Task<long> AuthorizeDelegate(long actor, long student, DateOnly day, string? account,
        string? name, string? phone, string? identityNumber, IFormFile? photo, CancellationToken ct)
    {
        await scope.RequireGuardian(actor, student, true, ct);
        var delegateName = AttendanceScope.Text(name, 150, "Họ tên người đón");
        var delegatePhone = AttendanceScope.Text(phone, 32, "Số điện thoại");
        var cccd = AttendanceScope.Text(identityNumber, 12, "CCCD");
        if (cccd.Length != 12 || !cccd.All(char.IsAsciiDigit))
            throw new AttendanceFailure(400, "CCCD phải gồm 12 chữ số.");
        var now = scope.UtcNow;
        if (day < scope.Today || day.DayNumber - scope.Today.DayNumber > MaxDelegationDaysAhead)
            throw new AttendanceFailure(400, "Chọn ngày đón hộ trong vòng 31 ngày tới.");
        var ends = AttendanceScope.UtcAt(day.AddDays(1), TimeOnly.MinValue);
        if (now > scope.DelegationCutoffUtc(day))
            throw new AttendanceFailure(400, "Đã qua hạn đăng ký cho ngày này. Vui lòng chọn ngày đón khác.");
        var classroom = await scope.Placements(day).Where(x => x.StudentId == student)
            .OrderByDescending(x => x.StartsOn).Select(x => (long?)x.ClassroomId).FirstOrDefaultAsync(ct)
            ?? throw new AttendanceFailure(409, "Trẻ chưa có lớp vào ngày đã chọn.");
        long? userId = null;
        if (!string.IsNullOrWhiteSpace(account))
        {
            var normalized = account.Trim().ToUpperInvariant();
            userId = await db.Users.Where(x => x.NormalizedUserName == normalized)
                .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct)
                ?? throw new AttendanceFailure(400, "Không tìm thấy tài khoản người đón đã đăng ký.");
            if (userId == actor || await db.GuardianStudents.AnyAsync(x =>
                    x.StudentId == student && x.GuardianUserId == userId && x.CanPickUp, ct))
                throw new AttendanceFailure(400, "Tài khoản này đã có quyền đón trẻ trực tiếp.");
        }

        var starts = userId is null ? AttendanceScope.UtcAt(day, TimeOnly.MinValue) : scope.DismissalUtc(day);
        if (photo is null || photo.Length is < 12 or > MaxPhotoBytes)
            throw new AttendanceFailure(400, "Cần ảnh JPEG hoặc PNG từ 12 byte đến 2 MB.");
        using var stream = new MemoryStream((int)photo.Length);
        await photo.CopyToAsync(stream, ct);
        var bytes = stream.ToArray();
        var mime = ImageType(bytes) ?? throw new AttendanceFailure(400, "Ảnh cần đúng định dạng JPEG hoặc PNG.");
        var protector = dataProtection.CreateProtector("Kms.Pickup.IdentityNumber.v1");
        await using var tx = await scope.LockClass(classroom, ct);
        var existing = await db.PickupDelegations.AsNoTracking().Where(x =>
                x.StudentId == student && x.GuardianUserId == actor && x.DelegateUserId == userId &&
                x.ValidUntilUtc == ends && x.RevokedAtUtc == null &&
                x.DelegateName == delegateName && x.DelegatePhone == delegatePhone)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.IdentityNumberCiphertext }).ToListAsync(ct);
        foreach (var candidate in existing)
            if (ReadGateIdentity(candidate.IdentityNumberCiphertext) == cccd) return candidate.Id;

        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var file = new StoredFile
        {
            StorageKey = key, OriginalName = mime == "image/png" ? "portrait.png" : "portrait.jpg",
            ContentType = mime, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            SizeBytes = bytes.Length, UploadedById = actor, UploadedAtUtc = now
        };
        var ciphertext = protector.Protect(cccd);
        Directory.CreateDirectory(photoDirectory);
        var path = Path.Combine(photoDirectory, key);
        try
        {
            await File.WriteAllBytesAsync(path, bytes, ct);
            db.StoredFiles.Add(file);
            await db.SaveChangesAsync(ct);
            var delegation = new PickupDelegation
            {
                StudentId = student, GuardianUserId = actor, DelegateUserId = userId,
                DelegateName = delegateName, DelegatePhone = delegatePhone, IdentityNumberCiphertext = ciphertext,
                PhotoFileId = file.Id, AuthorizedAtUtc = now, ValidFromUtc = starts, ValidUntilUtc = ends
            };
            db.PickupDelegations.Add(delegation);
            await db.SaveChangesAsync(ct);
            if (userId is null)
            {
                var teachers = await db.ClassAssignments.AsNoTracking().Where(x => x.ClassroomId == classroom &&
                    x.Role == ClassStaffRole.LeadTeacher && x.StartsOn <= day && (x.EndsOn == null || x.EndsOn >= day))
                    .Select(x => x.StaffUserId).ToListAsync(ct);
                var childName = await db.Students.Where(x => x.Id == student).Select(x => x.FullName).SingleAsync(ct);
                Notify(teachers, delegation.Id, "pickup.delegated", "Có đăng ký đón hộ",
                    $"Phụ huynh của {childName} đã đăng ký đón hộ ngày {day:dd/MM/yyyy}.", now, "/attend#gate-pickup-list");
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return delegation.Id;
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    private string? ReadGateIdentity(string protectedIdentity)
    {
        try
        {
            return dataProtection.CreateProtector("Kms.Pickup.IdentityNumber.v1").Unprotect(protectedIdentity);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public async Task<long> Scan(long actor, long student, string? token, long? delegationId, CancellationToken ct)
    {
        if (token is null || token.Length != 43 || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '_' and not '-'))
            throw new AttendanceFailure(400, "Mã QR không hợp lệ.");
        var hash = HashToken(token);
        var session = await db.PickupSessions.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash, ct)
            ?? throw new AttendanceFailure(404, "Mã QR không hợp lệ hoặc đã hết hạn.");
        await using var tx = await scope.LockClass(session.ClassroomId, ct);
        var now = scope.UtcNow;
        var day = AttendanceScope.LocalDate(now);
        if (!await db.PickupSessions.AnyAsync(x => x.Id == session.Id && x.SchoolDate == day &&
            x.ClosedAtUtc == null && x.ExpiresAtUtc > now, ct))
            throw new AttendanceFailure(409, "Mã QR đã hết hạn. Hãy quét mã mới của lớp.");
        await RequireRecipient(actor, student, delegationId, now, ct);
        var attendance = await db.AttendanceRecords.AsNoTracking().SingleOrDefaultAsync(x => x.StudentId == student &&
            x.SchoolDate == day && x.ClassroomId == session.ClassroomId && x.Status == AttendanceStatus.CheckedIn, ct)
            ?? throw new AttendanceFailure(409, "Trẻ chưa check-in tại lớp của mã QR hoặc đã được đón.");
        if (!await scope.Placements(day).AnyAsync(x => x.StudentId == student && x.ClassroomId == session.ClassroomId, ct))
            throw new AttendanceFailure(409, "Trẻ không thuộc lớp của mã QR.");
        var existing = await db.PickupRequests.AsNoTracking().Where(x =>
            x.AttendanceRecordId == attendance.Id && x.Status == PickupRequestStatus.Pending &&
            x.RequestedById == actor && x.PickupDelegationId == delegationId &&
            x.RequestedAtUtc > now.Subtract(ScanReviewWindow)).Select(x => (long?)x.Id).FirstOrDefaultAsync(ct);
        if (existing is not null)
            return existing.Value;
        var request = new PickupRequest
        {
            AttendanceRecordId = attendance.Id, PickupSessionId = session.Id, RequestedById = actor,
            PickupDelegationId = delegationId, Status = PickupRequestStatus.Pending, RequestedAtUtc = now
        };
        db.PickupRequests.Add(request);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return request.Id;
    }

    public async Task Review(long actor, long classroom, long requestId, bool release,
        string? rejectionReason, CancellationToken ct, string? identityLastFour = null)
    {
        var reason = release ? null : AttendanceScope.Text(rejectionReason, 500, "Lý do cảnh báo");
        await using var tx = await scope.LockClass(classroom, ct);
        var now = scope.UtcNow;
        var day = AttendanceScope.LocalDate(now);
        await scope.RequireTeacher(actor, classroom, day, ct);
        var result = await (from request in db.PickupRequests
                            join attendance in db.AttendanceRecords on request.AttendanceRecordId equals attendance.Id
                            where request.Id == requestId && attendance.ClassroomId == classroom && attendance.SchoolDate == day
                            select new { Request = request, Attendance = attendance }).SingleOrDefaultAsync(ct)
            ?? throw new AttendanceFailure(404, "Không tìm thấy yêu cầu đón trong lớp.");
        var pickup = result.Request;
        var record = result.Attendance;
        if (pickup.Status != PickupRequestStatus.Pending || record.Status != AttendanceStatus.CheckedIn ||
            pickup.RequestedAtUtc <= now.Subtract(ScanReviewWindow))
            throw new AttendanceFailure(409, "Yêu cầu đã xử lý, trẻ đã được đón hoặc quá thời gian xác nhận.");

        var recipients = await db.GuardianStudents.Where(x => x.StudentId == record.StudentId)
            .Select(x => x.GuardianUserId).ToListAsync(ct);
        pickup.ReviewedById = actor;
        pickup.ReviewedAtUtc = now;
        var topic = release ? "pickup.released" : "pickup.rejected";
        if (release)
        {
            PickupDelegation? delegation;
            if (pickup.PickupSessionId is null && pickup.PickupDelegationId is long authorizationId)
            {
                delegation = await RequireGateAuthorization(authorizationId, record.StudentId, now, ct);
                var identity = dataProtection.CreateProtector("Kms.Pickup.IdentityNumber.v1")
                    .Unprotect(delegation.IdentityNumberCiphertext);
                if (identityLastFour is null || identityLastFour.Length != 4 ||
                    !identity.EndsWith(identityLastFour, StringComparison.Ordinal))
                    throw new AttendanceFailure(400, "Bốn số cuối trên giấy tờ không khớp thông tin đã đăng ký.");
            }
            else
                delegation = await RequireRecipient(pickup.RequestedById, record.StudentId,
                    pickup.PickupDelegationId, now, ct);
            var recipient = delegation?.DelegateName ?? await db.Users.Where(x => x.Id == pickup.RequestedById)
                .Select(x => x.DisplayName).SingleAsync(ct);
            pickup.Status = PickupRequestStatus.Approved;
            record.Status = AttendanceStatus.CheckedOut;
            record.CheckedOutAtUtc = now;
            db.PickupHandovers.Add(new PickupHandover
            {
                AttendanceRecordId = record.Id, PickupRequestId = pickup.Id, ConfirmedById = actor,
                RecipientName = recipient, ReleasedAtUtc = now
            });
            await db.PickupRequests.Where(x => x.Id != pickup.Id && x.AttendanceRecordId == record.Id &&
                x.Status == PickupRequestStatus.Pending).ExecuteUpdateAsync(set => set
                    .SetProperty(x => x.Status, PickupRequestStatus.Rejected)
                    .SetProperty(x => x.ReviewedAtUtc, now)
                    .SetProperty(x => x.ReviewedById, actor)
                    .SetProperty(x => x.RejectionReason, "Trẻ đã được bàn giao qua yêu cầu khác."), ct);
            Notify(recipients, pickup.Id, topic, "Đã bàn giao trẻ", $"Người nhận: {recipient}.", now);
        }
        else
        {
            pickup.Status = PickupRequestStatus.Rejected;
            pickup.RejectionReason = reason;
            db.SecurityAlerts.Add(new SecurityAlert
            {
                ClassroomId = classroom, PickupRequestId = pickup.Id,
                RaisedById = actor, Reason = reason!, RaisedAtUtc = now
            });
            var managementRole = configuration["Attendance:ManagementRole"] ?? "SchoolManagement";
            var management = await (from membership in db.UserRoles
                                    join role in db.Roles on membership.RoleId equals role.Id
                                    where role.NormalizedName == managementRole.ToUpperInvariant()
                                    select membership.UserId).ToListAsync(ct);
            Notify(recipients.Concat(management), pickup.Id, topic, "Cảnh báo đón trẻ",
                "Giáo viên đã giữ trẻ tại lớp. Vui lòng liên hệ nhà trường để xác minh.", now);
        }
        scope.Audit(actor, topic, "pickupRequest", pickup.Id, pickup.Status.ToString(), now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task BeginGatePickup(long actor, long classroom, long delegationId, CancellationToken ct)
    {
        await using var tx = await scope.LockClass(classroom, ct);
        var now = scope.UtcNow;
        var day = AttendanceScope.LocalDate(now);
        await scope.RequireTeacher(actor, classroom, day, ct);
        var record = await (from authorization in db.PickupDelegations
                            join attendance in db.AttendanceRecords on authorization.StudentId equals attendance.StudentId
                            where authorization.Id == delegationId && attendance.ClassroomId == classroom &&
                                attendance.SchoolDate == day && attendance.Status == AttendanceStatus.CheckedIn
                            select attendance).SingleOrDefaultAsync(ct)
            ?? throw new AttendanceFailure(404, "Trẻ chưa check-in hoặc đã được bàn giao.");
        var authorizationAtGate = await RequireGateAuthorization(delegationId, record.StudentId, now, ct);
        if (!await db.PickupRequests.AnyAsync(x => x.AttendanceRecordId == record.Id && x.PickupDelegationId == delegationId &&
                x.Status == PickupRequestStatus.Pending && x.RequestedAtUtc > now.Subtract(ScanReviewWindow), ct))
        {
            db.PickupRequests.Add(new PickupRequest
            {
                AttendanceRecordId = record.Id, RequestedById = authorizationAtGate.GuardianUserId,
                PickupDelegationId = delegationId, Status = PickupRequestStatus.Pending, RequestedAtUtc = now
            });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    private async Task<PickupDelegation> RequireGateAuthorization(long delegationId, long studentId, DateTime now, CancellationToken ct)
    {
        var tomorrow = AttendanceScope.UtcAt(AttendanceScope.LocalDate(now).AddDays(1), TimeOnly.MinValue);
        var authorization = await db.PickupDelegations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == delegationId &&
            x.StudentId == studentId && x.DelegateUserId == null && x.RevokedAtUtc == null &&
            x.ValidFromUtc < tomorrow && x.ValidUntilUtc > now, ct)
            ?? throw new AttendanceFailure(409, "Ủy quyền đón hộ chưa có hiệu lực hoặc đã hết hạn.");
        await scope.RequireGuardian(authorization.GuardianUserId, studentId, true, ct);
        return authorization;
    }

    public async Task<(string Path, string ContentType)> ReadPortrait(long actor, long classroom,
        long requestId, CancellationToken ct)
    {
        var now = scope.UtcNow;
        var day = AttendanceScope.LocalDate(now);
        await scope.RequireTeacher(actor, classroom, day, ct);
        var file = await (from request in db.PickupRequests.AsNoTracking()
                          join attendance in db.AttendanceRecords on request.AttendanceRecordId equals attendance.Id
                          join delegation in db.PickupDelegations on request.PickupDelegationId equals (long?)delegation.Id
                          join portrait in db.StoredFiles on delegation.PhotoFileId equals portrait.Id
                          where request.Id == requestId && request.Status == PickupRequestStatus.Pending &&
                                request.RequestedAtUtc > now.Subtract(ScanReviewWindow) &&
                                attendance.ClassroomId == classroom && attendance.SchoolDate == day &&
                                delegation.RevokedAtUtc == null && delegation.ValidUntilUtc > now
                          select portrait).SingleOrDefaultAsync(ct);
        if (file is null || !IsLocalPhoto(file))
            throw new AttendanceFailure(404, "Ảnh đối chiếu không khả dụng.");
        return (Path.Combine(photoDirectory, file.StorageKey), file.ContentType);
    }

    private async Task<PickupDelegation?> RequireRecipient(long actor, long student,
        long? delegationId, DateTime now, CancellationToken ct)
    {
        if (delegationId is null)
        {
            await scope.RequireGuardian(actor, student, true, ct);
            return null;
        }
        var result = await (from delegation in db.PickupDelegations.AsNoTracking()
                            join guardian in db.GuardianStudents on new { delegation.StudentId, delegation.GuardianUserId }
                                equals new { guardian.StudentId, guardian.GuardianUserId }
                            join file in db.StoredFiles on delegation.PhotoFileId equals file.Id
                            where delegation.Id == delegationId && delegation.StudentId == student &&
                                  delegation.DelegateUserId == actor && guardian.CanPickUp &&
                                  delegation.RevokedAtUtc == null && delegation.ValidFromUtc <= now &&
                                  delegation.ValidUntilUtc > now
                            select new { Delegation = delegation, File = file }).SingleOrDefaultAsync(ct);
        if (result is null || !IsLocalPhoto(result.File))
            throw new AttendanceFailure(403, "Quyền đón hộ hoặc ảnh đối chiếu không hợp lệ.");
        return result.Delegation;
    }

    private bool IsLocalPhoto(StoredFile file) =>
        file.StorageKey.Length == 48 && file.StorageKey.All(Uri.IsHexDigit) &&
        file.ContentType is "image/jpeg" or "image/png" && File.Exists(Path.Combine(photoDirectory, file.StorageKey));

    private void Notify(IEnumerable<long> recipients, long requestId, string eventName,
        string title, string body, DateTime now, string relativeUrl = "/attend") =>
        db.Notifications.AddRange(recipients.Distinct().Select(id => new Notification
        {
            RecipientId = id, EventKey = $"{eventName}:{requestId}", Title = title, Body = body,
            RelativeUrl = relativeUrl, CreatedAtUtc = now
        }));

    private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string? ImageType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return "image/png";
        if (bytes.StartsWith(new byte[] { 255, 216, 255 }) && bytes.EndsWith(new byte[] { 255, 217 }))
            return "image/jpeg";
        return null;
    }
}
