using System.Security.Claims;
using Kms.Web.Attendance;
using Kms.Web.Camera;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Pages;

public sealed record NoticePanel(IReadOnlyList<Notification> Notifications, long? StudentId = null, string? PushKey = null);

[Authorize]
public sealed class NoticesModel(KmsDbContext db, AttendanceScope scope, JournalPushSettings push, IConfiguration config,
    CameraScope camera) : PageModel
{
    private long Actor => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public DateOnly Today => scope.Today;
    public NoticePanel Panel { get; private set; } = new([]);
    private IQueryable<Notification> Inbox => db.Notifications.Where(x => x.RecipientId == Actor);

    public async Task OnGetAsync(CancellationToken ct)
    {
        var notices = await Inbox.AsNoTracking().OrderByDescending(x => x.Id).Take(30).ToListAsync(ct);
        Panel = new(notices, PushKey: push.PublicKey);
    }

    public Task<IActionResult> OnPostReadAsync(long notificationId, CancellationToken ct) =>
        MarkReadAsync(Inbox.Where(x => x.Id == notificationId), ct);

    public Task<IActionResult> OnPostReadAllAsync(CancellationToken ct) => MarkReadAsync(Inbox, ct);

    private async Task<IQueryable<Notification>> ModuleInboxAsync(string module, CancellationToken ct)
    {
        var inbox = Inbox.Where(n => n.RelativeUrl != null &&
            (n.RelativeUrl == module || n.RelativeUrl.StartsWith(module + "?") || n.RelativeUrl.StartsWith(module + "#")));
        if (module != "/camera") return inbox;

        var hasStaffAccess = User.IsInRole(camera.ManagementRole) || User.IsInRole(camera.TechnicianRole) ||
            await camera.Assignments(Actor, camera.Today).AnyAsync(ct);
        var hiddenIds = await camera.HiddenRequests(Actor, hasStaffAccess).Select(request => request.Id).ToListAsync(ct);
        var hiddenLinks = hiddenIds.Select(id => $"/camera?request={id}").ToList();
        return inbox.Where(n => n.EventKey.StartsWith("camera-") && !hiddenLinks.Contains(n.RelativeUrl!));
    }

    private static bool IsPopupModule(string module) =>
        module is "/tuyen-sinh" or "/suc-khoe" or "/attend" or "/thuc-don" or "/cong-viec" or "/hoc-phi" or "/bao-cao" or "/camera";

    public async Task<IActionResult> OnGetModuleAsync(string module, CancellationToken ct)
    {
        if (!IsPopupModule(module)) return BadRequest();
        Response.Headers.CacheControl = "no-store";
        var inbox = await ModuleInboxAsync(module, ct);
        var unreadCount = await inbox.CountAsync(n => n.ReadAtUtc == null, ct);
        var rows = await inbox.AsNoTracking().OrderByDescending(n => n.Id).Take(100)
            .Select(n => new { n.Id, n.Title, n.Body, n.RelativeUrl, n.EventKey, IsRead = n.ReadAtUtc != null }).ToListAsync(ct);
        var items = rows.Select(n => new { n.Id, n.Title, n.Body, RelativeUrl = LinkToItem(n.Id, n.RelativeUrl, n.EventKey), n.IsRead });
        var pending = module == "/tuyen-sinh" && User.IsInRole(SchoolSetup.Management(config))
            ? await db.EnrollmentApplications.Where(a => a.Status == AdmissionStatus.Submitted)
                .OrderByDescending(a => a.Id).Take(100).Select(a => new { a.Id, a.ChildName }).ToListAsync(ct)
            : null;
        return new JsonResult(new { Items = items, Pending = pending, UnreadCount = unreadCount });
    }

    private static string? LinkToItem(long noticeId, string? url, string eventKey)
    {
        if (url == "/cong-viec") return $"/cong-viec#tin-{noticeId}";
        var parts = eventKey.Split(':', 3);
        if (parts.Length < 2 || !long.TryParse(parts[1], out var id) || id <= 0) return url;
        if (url == "/thuc-don" && parts[0] is ("menu-submitted" or "menu-published"))
            return $"/thuc-don?menuId={id}";
        if (url == "/suc-khoe" && parts[0].StartsWith("health-", StringComparison.Ordinal))
        {
            var panel = parts[0] == "health-allergy" ? "allergy-panel" :
                parts.Length == 3 && parts[2].StartsWith("exam:", StringComparison.Ordinal) ? "exam-panel" : "growth-records-panel";
            return $"/suc-khoe?studentId={id}#{panel}";
        }
        return url;
    }

    public async Task<IActionResult> OnPostReadItemAsync(string module, long id, CancellationToken ct)
    {
        if (!IsPopupModule(module)) return BadRequest();
        var now = scope.UtcNow;
        var inbox = await ModuleInboxAsync(module, ct);
        var marked = await inbox.Where(n => n.Id == id && n.ReadAtUtc == null)
            .ExecuteUpdateAsync(x => x.SetProperty(n => n.ReadAtUtc, now), ct);
        return new JsonResult(new { Marked = marked });
    }

    public async Task<IActionResult> OnPostReadModuleAsync(string module, CancellationToken ct)
    {
        if (module is not ("/suc-khoe" or "/attend" or "/thuc-don")) return BadRequest();
        var now = scope.UtcNow;
        await Inbox.Where(n => n.ReadAtUtc == null && n.RelativeUrl != null &&
                (n.RelativeUrl == module || n.RelativeUrl.StartsWith(module + "?") || n.RelativeUrl.StartsWith(module + "#")))
            .ExecuteUpdateAsync(x => x.SetProperty(n => n.ReadAtUtc, now), ct);
        return LocalRedirect(module + (module == "/attend" ? "#notices" : module == "/suc-khoe" ? "#notices-panel" : ""));
    }

    private async Task<IActionResult> MarkReadAsync(IQueryable<Notification> notices, CancellationToken ct)
    {
        var now = scope.UtcNow;
        await notices.Where(x => x.ReadAtUtc == null).ExecuteUpdateAsync(x => x.SetProperty(n => n.ReadAtUtc, now), ct);
        return RedirectToPage();
    }
}
