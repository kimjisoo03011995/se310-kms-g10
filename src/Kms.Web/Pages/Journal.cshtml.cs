using System.Globalization;
using System.Security.Claims;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Pages;

[Authorize]
public sealed class JournalModel(KmsDbContext db, AttendanceScope scope, JournalService journal) : PageModel
{
    private long Actor => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);
    public DateOnly Today => scope.Today;
    [BindProperty(SupportsGet = true)] public long? StudentId { get; set; }
    public Student? Child { get; private set; }
    public IReadOnlyList<Student> Children { get; private set; } = [];
    public bool CanPublish { get; private set; }
    public IReadOnlyList<KmsUser> Recipients { get; private set; } = [];
    public IReadOnlyList<DailyJournal> Journals { get; private set; } = [];
    public DailyJournal? Current { get; private set; }
    public IReadOnlyList<ChatEntry> Messages { get; private set; } = [];
    public IReadOnlyList<Notification> Notifications { get; private set; } = [];
    public sealed record ChatEntry(Message Message, string Sender, string Recipient, bool IsMine);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var myRooms = scope.Assignments(Actor, Today).Select(x => x.ClassroomId);
        var placements = scope.Placements(Today);
        var eligible = db.Students.AsNoTracking().Where(x =>
            db.GuardianStudents.Any(g => g.StudentId == x.Id && g.GuardianUserId == Actor) ||
            placements.Any(p => p.StudentId == x.Id && myRooms.Contains(p.ClassroomId)));
        Children = await eligible.OrderBy(x => x.FullName).ToListAsync(ct);
        if (StudentId.HasValue && !Children.Any(x => x.Id == StudentId.Value)) return NotFound();
        Child = StudentId is null ? Children.FirstOrDefault() : Children.Single(x => x.Id == StudentId);
        Notifications = await db.Notifications.AsNoTracking().Where(x => x.RecipientId == Actor)
            .OrderByDescending(x => x.Id).Take(30).ToListAsync(ct);
        if (Child is null) return Page();

        StudentId = Child.Id;
        var id = Child.Id;
        var guardians = db.GuardianStudents.Where(x => x.StudentId == id);
        var isGuardian = await guardians.AnyAsync(x => x.GuardianUserId == Actor, ct);
        var teachers = journal.StaffFor(id, Today);
        CanPublish = await teachers.AnyAsync(x => x.StaffUserId == Actor, ct);
        Recipients = await db.Users.AsNoTracking().Where(x => x.Id != Actor &&
                ((isGuardian && teachers.Any(t => t.StaffUserId == x.Id)) ||
                 (CanPublish && guardians.Any(g => g.GuardianUserId == x.Id)))).OrderBy(x => x.DisplayName).ToListAsync(ct);
        Journals = await db.DailyJournals.AsNoTracking().Where(x => x.StudentId == id && x.PublishedAtUtc != null &&
            (isGuardian || db.ClassAssignments.Any(a => a.StaffUserId == Actor && a.ClassroomId == x.ClassroomId &&
                a.StartsOn <= x.SchoolDate && (a.EndsOn == null || a.EndsOn >= x.SchoolDate))))
            .OrderByDescending(x => x.SchoolDate).Take(25).ToListAsync(ct);
        Current = Journals.FirstOrDefault(x => x.SchoolDate == Today);
        Messages = await (from msg in db.Messages.AsNoTracking()
                          join sender in db.Users on msg.SenderId equals sender.Id
                          join recipient in db.Users on msg.RecipientId equals recipient.Id
                          where msg.StudentId == id && (msg.SenderId == Actor || msg.RecipientId == Actor)
                          orderby msg.Id descending
                          select new ChatEntry(msg, sender.DisplayName, recipient.DisplayName, msg.SenderId == Actor))
            .Take(40).ToListAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnGetNewNoticesAsync(long after, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var notices = await db.Notifications.AsNoTracking().Where(x => x.RecipientId == Actor && x.Id > after)
            .OrderBy(x => x.Id).Take(30).Select(x => new { x.Id, x.Title, x.Body }).ToListAsync(ct);
        return new JsonResult(notices);
    }

    public Task<IActionResult> OnPostPublishAsync(DateOnly day, string? meals, string? sleep, string? hygiene,
        string? activities, string? health, bool urgent, CancellationToken ct) => Save(async () =>
    {
        await journal.Publish(Actor, RequiredChild(), day, meals, sleep, hygiene, activities, health, urgent, ct);
        return "Đã đăng nhật ký cho phụ huynh.";
    }, ct);

    public Task<IActionResult> OnPostSendAsync(long recipient, string? body, CancellationToken ct) => Save(async () =>
    {
        await journal.Send(Actor, RequiredChild(), recipient, body, ct);
        return "Đã gửi tin nhắn.";
    }, ct);

    public Task<IActionResult> OnPostReadAsync(long? notificationId, long? messageId, CancellationToken ct) => Save(async () =>
    {
        var now = scope.UtcNow;
        if (notificationId is not null)
            await db.Notifications.Where(x => x.Id == notificationId && x.RecipientId == Actor && x.ReadAtUtc == null)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.ReadAtUtc, now), ct);
        if (messageId is not null)
            await db.Messages.Where(x => x.Id == messageId && x.StudentId == StudentId && x.RecipientId == Actor && x.ReadAtUtc == null)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.ReadAtUtc, now), ct);
        return "Đã cập nhật trạng thái đọc.";
    }, ct);

    private long RequiredChild() => StudentId ?? throw new AttendanceFailure(400, "Hãy chọn trẻ.");

    private async Task<IActionResult> Save(Func<Task<string>> action, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            try
            {
                TempData["Success"] = await action();
                return RedirectToPage(new { StudentId });
            }
            catch (AttendanceFailure ex) when (ex.Status == 403) { return Forbid(); }
            catch (AttendanceFailure ex) { ModelState.AddModelError("", ex.Message); }
        }
        return await OnGetAsync(ct);
    }
}
