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
[RequestSizeLimit(4 * 1024 * 1024)]
public sealed class JournalModel(KmsDbContext db, AttendanceScope scope, JournalService journal,
    JournalPushSubscriptions subscriptions, JournalPushSettings push) : PageModel
{
    private long Actor => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);
    public DateOnly Today => scope.Today;
    public string? PushKey => push.PublicKey;
    [BindProperty(SupportsGet = true)] public long? StudentId { get; set; }
    public Student? Child { get; private set; }
    public IReadOnlyList<Student> Children { get; private set; } = [];
    public bool CanPublish { get; private set; }
    public IReadOnlyList<KmsUser> Recipients { get; private set; } = [];
    public IReadOnlyList<DailyJournal> Journals { get; private set; } = [];
    public ILookup<long, AttachmentLink> Attachments { get; private set; } = Array.Empty<AttachmentLink>().ToLookup(x => x.JournalId);
    public DailyJournal? Current { get; private set; }
    public IReadOnlyList<ChatEntry> Messages { get; private set; } = [];
    public int UnreadMessageCount { get; private set; }
    public IReadOnlyDictionary<long, int> UnreadMessagesByStudent { get; private set; } = new Dictionary<long, int>();
    public IReadOnlyList<Notification> Notifications { get; private set; } = [];
    private IQueryable<Notification> JournalInbox => db.Notifications.Where(x => x.RecipientId == Actor &&
        (x.EventKey.StartsWith("journal.published:") || x.EventKey.StartsWith("journal.health:")));
    public sealed record ChatEntry(Message Message, string Sender, string Recipient, bool IsMine);
    public sealed record AttachmentLink(long JournalId, long FileId, string Name);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var myRooms = scope.Assignments(Actor, Today).Select(x => x.ClassroomId);
        var placements = scope.Placements(Today);
        var eligible = db.Students.AsNoTracking().Where(x =>
            db.GuardianStudents.Any(g => g.StudentId == x.Id && g.GuardianUserId == Actor) ||
            placements.Any(p => p.StudentId == x.Id && myRooms.Contains(p.ClassroomId)));
        Children = await eligible.OrderBy(x => x.FullName).ToListAsync(ct);
        if (StudentId.HasValue && !Children.Any(x => x.Id == StudentId.Value)) return NotFound();
        if (Children.Count == 0 && !await myRooms.AnyAsync(ct)) return RedirectToPage("/Notices");
        var childIds = Children.Select(x => x.Id).ToArray();
        var unreadThreads = await db.Messages.AsNoTracking()
            .Where(x => x.RecipientId == Actor && x.ReadAtUtc == null && childIds.Contains(x.StudentId))
            .GroupBy(x => x.StudentId)
            .Select(group => new { StudentId = group.Key, Count = group.Count(), Latest = group.Max(x => x.Id) })
            .OrderByDescending(x => x.Latest).ToListAsync(ct);
        UnreadMessagesByStudent = unreadThreads.ToDictionary(x => x.StudentId, x => x.Count);
        Child = StudentId is null
            ? Children.FirstOrDefault(x => x.Id == unreadThreads.FirstOrDefault()?.StudentId) ?? Children.FirstOrDefault()
            : Children.Single(x => x.Id == StudentId);
        Notifications = await JournalInbox.AsNoTracking()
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
        Journals = await journal.VisibleTo(Actor).Where(x => x.StudentId == id)
            .OrderByDescending(x => x.SchoolDate).Take(25).ToListAsync(ct);
        if (Journals.Count > 0)
        {
            var ids = Journals.Select(x => x.Id).ToArray();
            var files = await (from link in db.JournalAttachments
                               join file in db.StoredFiles on link.StoredFileId equals file.Id
                               where ids.Contains(link.DailyJournalId)
                               orderby file.Id
                               select new AttachmentLink(link.DailyJournalId, file.Id, file.OriginalName)).ToListAsync(ct);
            Attachments = files.ToLookup(x => x.JournalId);
        }
        Current = Journals.FirstOrDefault(x => x.SchoolDate == Today);
        UnreadMessageCount = UnreadMessagesByStudent.GetValueOrDefault(id);
        Messages = await (from msg in db.Messages.AsNoTracking()
                          join sender in db.Users on msg.SenderId equals sender.Id
                          join recipient in db.Users on msg.RecipientId equals recipient.Id
                          where msg.StudentId == id && (msg.SenderId == Actor || msg.RecipientId == Actor)
                          orderby (msg.RecipientId == Actor && msg.ReadAtUtc == null) descending, msg.Id descending
                          select new ChatEntry(msg, sender.DisplayName, recipient.DisplayName, msg.SenderId == Actor))
            .Take(40).ToListAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnGetNewNoticesAsync(long after, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var notices = await JournalInbox.AsNoTracking().Where(x => x.Id > after)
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
    }, ct, "messages-section");

    public Task<IActionResult> OnPostAttachmentAsync(long journalId, IFormFile? attachment, CancellationToken ct) =>
        Save(async () =>
        {
            StudentId = await journal.AddAttachment(Actor, journalId, attachment, ct);
            return "Đã đính kèm tệp nhật ký.";
        }, ct);

    public async Task<IActionResult> OnGetAttachmentAsync(long journalId, long fileId, CancellationToken ct)
    {
        var result = await journal.ReadAttachment(Actor, journalId, fileId, ct);
        if (result is not { } attachment) return NotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return PhysicalFile(attachment.Path, attachment.File.ContentType, attachment.File.OriginalName);
    }

    public async Task<IActionResult> OnPostPushSubscriptionAsync(string? endpoint, string? publicKey, string? authSecret,
        bool disable, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest();
        try
        {
            if (disable) await subscriptions.Disable(Actor, endpoint, ct);
            else await subscriptions.Enable(Actor, endpoint, publicKey, authSecret, ct);
            return StatusCode(StatusCodes.Status204NoContent);
        }
        catch (AttendanceFailure failure)
        {
            return StatusCode(failure.Status, failure.Message);
        }
    }

    public Task<IActionResult> OnPostReadAsync(long? notificationId, long? messageId, CancellationToken ct) => Save(async () =>
    {
        var now = scope.UtcNow;
        if (notificationId is not null)
            await JournalInbox.Where(x => x.Id == notificationId && x.ReadAtUtc == null)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.ReadAtUtc, now), ct);
        if (messageId is not null)
        {
            await db.Messages.Where(x => x.Id == messageId && x.StudentId == StudentId && x.RecipientId == Actor && x.ReadAtUtc == null)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.ReadAtUtc, now), ct);
            await db.Notifications.Where(x => x.RecipientId == Actor && x.EventKey == $"journal.message:{messageId}" && x.ReadAtUtc == null)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.ReadAtUtc, now), ct);
        }
        return "Đã cập nhật trạng thái đọc.";
    }, ct, messageId is not null ? "messages-section" : null);

    public Task<IActionResult> OnPostReadAllAsync(CancellationToken ct) => Save(async () =>
    {
        var now = scope.UtcNow;
        await JournalInbox.Where(x => x.ReadAtUtc == null)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.ReadAtUtc, now), ct);
        return "Đã đánh dấu tất cả thông báo là đã đọc.";
    }, ct);

    private long RequiredChild() => StudentId ?? throw new AttendanceFailure(400, "Hãy chọn trẻ.");

    private async Task<IActionResult> Save(Func<Task<string>> action, CancellationToken ct, string? fragment = null)
    {
        if (ModelState.IsValid)
        {
            try
            {
                TempData["Success"] = await action();
                return RedirectToPage("/Journal", pageHandler: null, routeValues: new { StudentId }, fragment: fragment);
            }
            catch (AttendanceFailure ex) when (ex.Status == 403) { return Forbid(); }
            catch (AttendanceFailure ex) when (ex.Status == 404) { return NotFound(); }
            catch (AttendanceFailure ex) { ModelState.AddModelError("", ex.Message); }
        }
        return await OnGetAsync(ct);
    }
}
