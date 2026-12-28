using System.Security.Cryptography;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.School;

public sealed class JournalService(KmsDbContext db, AttendanceScope scope, IWebHostEnvironment environment)
{
    private const int AttachmentLimit = 3 * 1024 * 1024;
    private readonly string attachmentDirectory = Path.Combine(environment.ContentRootPath, "App_Data", "journal-attachments");

    public IQueryable<DailyJournal> VisibleTo(long actor) =>
        db.DailyJournals.AsNoTracking().Where(x => x.PublishedAtUtc != null &&
            (db.GuardianStudents.Any(g => g.GuardianUserId == actor && g.StudentId == x.StudentId) ||
             db.ClassAssignments.Any(a => a.StaffUserId == actor && a.ClassroomId == x.ClassroomId &&
                 a.StartsOn <= x.SchoolDate && (a.EndsOn == null || a.EndsOn >= x.SchoolDate))));

    public IQueryable<ClassAssignment> StaffFor(long student, DateOnly day) =>
        from placement in scope.Placements(day)
        join assignment in db.ClassAssignments.AsNoTracking() on placement.ClassroomId equals assignment.ClassroomId
        where placement.StudentId == student && assignment.Role == ClassStaffRole.LeadTeacher && assignment.StartsOn <= day &&
              (assignment.EndsOn == null || assignment.EndsOn >= day)
        select assignment;

    public async Task Publish(long actor, long student, DateOnly day, string? meals, string? sleep,
        string? hygiene, string? activities, string? health, bool urgent, CancellationToken ct)
    {
        if (day == default || day > scope.Today)
            throw new AttendanceFailure(400, "Ngày nhật ký không hợp lệ.");
        var room = await StaffFor(student, day).Where(x => x.StaffUserId == actor).Select(x => (long?)x.ClassroomId)
            .FirstOrDefaultAsync(ct) ?? throw new AttendanceFailure(403, "Bạn không phụ trách trẻ vào ngày đã chọn.");
        await using var tx = await scope.LockClass(room, ct);
        if (!await StaffFor(student, day).AnyAsync(x => x.StaffUserId == actor && x.ClassroomId == room, ct))
            throw new AttendanceFailure(403, "Bạn không phụ trách trẻ vào ngày đã chọn.");
        meals = Optional(meals, 1000, "Ăn uống");
        sleep = Optional(sleep, 1000, "Giấc ngủ");
        hygiene = Optional(hygiene, 1000, "Vệ sinh");
        activities = Optional(activities, 2000, "Hoạt động");
        health = Optional(health, 1000, "Sức khỏe");
        if (meals is null && sleep is null && hygiene is null && activities is null && health is null)
            throw new AttendanceFailure(400, "Nhập ít nhất một nội dung nhật ký.");
        if (urgent && health is null)
            throw new AttendanceFailure(400, "Nhập ghi chú sức khỏe trước khi gửi cảnh báo.");
        var journal = await db.DailyJournals.SingleOrDefaultAsync(x =>
            x.StudentId == student && x.SchoolDate == day, ct);
        if (journal is null)
        {
            journal = new DailyJournal { StudentId = student, ClassroomId = room, SchoolDate = day, AuthorUserId = actor };
            db.DailyJournals.Add(journal);
        }
        if (journal.ClassroomId != room)
            throw new AttendanceFailure(409, "Nhật ký ngày này thuộc lớp khác.");
        journal.AuthorUserId = actor;
        journal.Meals = meals;
        journal.Sleep = sleep;
        journal.Hygiene = hygiene;
        journal.Activities = activities;
        journal.HealthNotes = health;
        journal.IsUrgent = urgent;
        journal.PublishedAtUtc = scope.UtcNow;
        await db.SaveChangesAsync(ct);
        var eventKey = urgent ? $"journal.health:{journal.Id}" : $"journal.published:{journal.Id}";
        var recipients = await db.GuardianStudents.Where(x => x.StudentId == student)
            .Select(x => x.GuardianUserId).Where(id => !db.Notifications.Any(x =>
                x.RecipientId == id && x.EventKey == eventKey)).ToListAsync(ct);
        foreach (var id in recipients)
            await Notify(id, eventKey, urgent ? "Cảnh báo sức khỏe" : "Nhật ký của trẻ",
                urgent ? "Giáo viên đã gửi ghi chú sức khỏe cần xem." : "Giáo viên đã đăng nhật ký trong ngày.", student, urgent, ct);
        scope.Audit(actor, "journal.publish", nameof(DailyJournal), journal.Id, "Succeeded", scope.UtcNow);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task Send(long actor, long student, long recipient, string? body, CancellationToken ct)
    {
        body = AttendanceScope.Text(body, 4000, "Tin nhắn");
        var guardian = db.GuardianStudents.Where(x => x.StudentId == student);
        var staff = StaffFor(student, scope.Today);
        var betweenGuardianAndStaff =
            (await guardian.AnyAsync(x => x.GuardianUserId == actor, ct) && await staff.AnyAsync(x => x.StaffUserId == recipient, ct)) ||
            (await staff.AnyAsync(x => x.StaffUserId == actor, ct) && await guardian.AnyAsync(x => x.GuardianUserId == recipient, ct));
        if (actor == recipient || !betweenGuardianAndStaff)
            throw new AttendanceFailure(403, "Người nhận phải là phụ huynh hoặc nhân viên lớp hiện tại của trẻ.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var message = new Message { StudentId = student, SenderId = actor, RecipientId = recipient,
            Body = body, SentAtUtc = scope.UtcNow };
        db.Messages.Add(message);
        await db.SaveChangesAsync(ct);
        await Notify(recipient, $"journal.message:{message.Id}", "Tin nhắn mới",
            "Bạn có tin nhắn trong sổ liên lạc.", student, true, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<long> AddAttachment(long actor, long journalId, IFormFile? attachment, CancellationToken ct)
    {
        var journal = await VisibleTo(actor).SingleOrDefaultAsync(x => x.Id == journalId, ct)
            ?? throw new AttendanceFailure(404, "Không tìm thấy nhật ký.");
        await using var tx = await scope.LockClass(journal.ClassroomId, ct);
        await scope.RequireTeacher(actor, journal.ClassroomId, journal.SchoolDate, ct);
        if (await db.JournalAttachments.CountAsync(x => x.DailyJournalId == journal.Id, ct) >= 5)
            throw new AttendanceFailure(400, "Mỗi nhật ký lưu tối đa 5 tệp.");
        if (attachment is null || attachment.Length is < 8 or > AttachmentLimit)
            throw new AttendanceFailure(400, "Chọn một tệp PDF, JPEG hoặc PNG tối đa 3 MB.");

        using var buffer = new MemoryStream((int)attachment.Length);
        await attachment.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        var (type, extension) = AttachmentType(bytes);
        var file = new StoredFile
        {
            StorageKey = Guid.NewGuid().ToString("N"), OriginalName = "nhat-ky." + extension,
            ContentType = type, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)), SizeBytes = bytes.Length,
            UploadedById = actor, UploadedAtUtc = scope.UtcNow
        };
        Directory.CreateDirectory(attachmentDirectory);
        var path = Path.Combine(attachmentDirectory, file.StorageKey);
        try
        {
            await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await stream.WriteAsync(bytes, ct);
            db.StoredFiles.Add(file);
            await db.SaveChangesAsync(ct);
            db.JournalAttachments.Add(new JournalAttachment { DailyJournalId = journal.Id, StoredFileId = file.Id });
            scope.Audit(actor, "journal.attachment.add", nameof(DailyJournal), journal.Id, "Succeeded", scope.UtcNow);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        return journal.StudentId;
    }

    public async Task<(string Path, StoredFile File)?> ReadAttachment(long actor, long journalId, long fileId,
        CancellationToken ct)
    {
        var file = await (from journal in VisibleTo(actor)
                          join link in db.JournalAttachments on journal.Id equals link.DailyJournalId
                          join item in db.StoredFiles on link.StoredFileId equals item.Id
                          where journal.Id == journalId && item.Id == fileId
                          select item).SingleOrDefaultAsync(ct);
        if (file is null || !Guid.TryParseExact(file.StorageKey, "N", out _)) return null;
        var path = Path.Combine(attachmentDirectory, file.StorageKey);
        return File.Exists(path) ? (path, file) : null;
    }

    private static (string Type, string Extension) AttachmentType(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith("%PDF-"u8)) return ("application/pdf", "pdf");
        if (data.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF })) return ("image/jpeg", "jpg");
        if (data.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ("image/png", "png");
        throw new AttendanceFailure(400, "Tệp nhật ký phải có định dạng PDF, JPEG hoặc PNG.");
    }

    private async Task Notify(long recipient, string key, string title, string body, long student, bool push,
        CancellationToken ct)
    {
        var notice = new Notification
        {
            RecipientId = recipient, EventKey = key, Title = title, Body = body,
            CreatedAtUtc = scope.UtcNow, RelativeUrl = $"/so-lien-lac?StudentId={student}"
        };
        db.Notifications.Add(notice);
        if (!push) return;
        var devices = await db.Database.SqlQuery<long>(
            $"SELECT Id AS Value FROM journal_push_devices WHERE UserId = {recipient} FOR SHARE").ToListAsync(ct);
        foreach (var device in devices)
            db.JournalPushDeliveries.Add(new JournalPushDelivery
            {
                DeviceId = device, Notification = notice, NextAttemptAtUtc = scope.UtcNow
            });
    }

    private static string? Optional(string? value, int max, string label) =>
        string.IsNullOrWhiteSpace(value) ? null : AttendanceScope.Text(value, max, label);
}
