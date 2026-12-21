using Kms.Web.Attendance;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.School;

public sealed class JournalService(KmsDbContext db, AttendanceScope scope)
{
    public IQueryable<ClassAssignment> StaffFor(long student, DateOnly day) =>
        from placement in scope.Placements(day)
        join assignment in db.ClassAssignments.AsNoTracking() on placement.ClassroomId equals assignment.ClassroomId
        where placement.StudentId == student && assignment.StartsOn <= day &&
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
            Notify(id, eventKey, urgent ? "Cảnh báo sức khỏe" : "Nhật ký của trẻ",
                urgent ? "Giáo viên đã gửi ghi chú sức khỏe cần xem." : "Giáo viên đã đăng nhật ký trong ngày.", student);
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
        Notify(recipient, $"journal.message:{message.Id}", "Tin nhắn mới", "Bạn có tin nhắn trong sổ liên lạc.", student);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Notify(long recipient, string key, string title, string body, long student) =>
        db.Notifications.Add(new Notification
        {
            RecipientId = recipient, EventKey = key, Title = title, Body = body,
            CreatedAtUtc = scope.UtcNow, RelativeUrl = $"/so-lien-lac?StudentId={student}"
        });

    private static string? Optional(string? value, int max, string label) =>
        string.IsNullOrWhiteSpace(value) ? null : AttendanceScope.Text(value, max, label);
}
