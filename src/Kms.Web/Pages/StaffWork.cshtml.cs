using System.Security.Claims;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Pages;

[Authorize]
public sealed class StaffWorkModel(KmsDbContext db, IConfiguration config, TimeProvider time) : PageModel
{
    private const string InboxPrefix = "staff-work:";
    private const string SentPrefix = "staff-sent:";
    private long Actor => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public bool IsManagement => User.IsInRole(SchoolSetup.Management(config));
    public IReadOnlyList<Recipient> People { get; private set; } = [];
    public IReadOnlyList<Notification> Items { get; private set; } = [];
    public sealed record Recipient(long Id, string Name, string Role);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!StaffWorkRoles.CanAccess(User, config)) return Forbid();
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostSendAsync(long recipientId, string? title, string? body, CancellationToken ct)
    {
        if (!StaffWorkRoles.CanAccess(User, config)) return Forbid();
        var cleanTitle = title?.Trim();
        var cleanBody = body?.Trim();
        var recipient = (await RecipientsAsync(ct)).FirstOrDefault(x => x.Id == recipientId);
        if (recipient is null || string.IsNullOrEmpty(cleanTitle) || cleanTitle.Length > 100 ||
            string.IsNullOrEmpty(cleanBody) || cleanBody.Length > 1000)
        {
            ModelState.AddModelError("", "Chọn người nhận, nhập tiêu đề tối đa 100 ký tự và nội dung tối đa 1.000 ký tự.");
            await LoadAsync(ct);
            return Page();
        }

        var now = time.GetUtcNow().UtcDateTime;
        var key = Guid.NewGuid().ToString("N");
        var sender = await db.Users.Where(x => x.Id == Actor).Select(x => x.DisplayName).SingleAsync(ct);
        var incomingTitle = $"{sender} · {cleanTitle}";
        db.Notifications.Add(new()
        {
            RecipientId = recipient.Id, EventKey = InboxPrefix + key, Title = incomingTitle[..Math.Min(160, incomingTitle.Length)],
            Body = cleanBody, CreatedAtUtc = now, RelativeUrl = "/cong-viec"
        });
        var sentTitle = $"Gửi {recipient.Name} · {cleanTitle}";
        db.Notifications.Add(new()
        {
            RecipientId = Actor, EventKey = SentPrefix + key, Title = sentTitle[..Math.Min(160, sentTitle.Length)],
            Body = cleanBody, CreatedAtUtc = now, ReadAtUtc = now
        });
        await db.SaveChangesAsync(ct);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReadAsync(long id, CancellationToken ct)
    {
        if (!StaffWorkRoles.CanAccess(User, config)) return Forbid();
        await db.Notifications.Where(x => x.Id == id && x.RecipientId == Actor && x.ReadAtUtc == null &&
                x.EventKey.StartsWith(InboxPrefix))
            .ExecuteUpdateAsync(x => x.SetProperty(n => n.ReadAtUtc, time.GetUtcNow().UtcDateTime), ct);
        return RedirectToPage();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        People = await RecipientsAsync(ct);
        Items = await db.Notifications.AsNoTracking().Where(x => x.RecipientId == Actor &&
                (x.EventKey.StartsWith(InboxPrefix) || x.EventKey.StartsWith(SentPrefix)))
            .OrderByDescending(x => x.Id).Take(50).ToListAsync(ct);
    }

    private async Task<IReadOnlyList<Recipient>> RecipientsAsync(CancellationToken ct)
    {
        IReadOnlyDictionary<string, string> labels = IsManagement ? StaffWorkRoles.Recipients(config) :
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [SchoolSetup.Management(config)] = "Ban giám hiệu" };
        var keys = labels.Keys.Select(x => x.ToUpperInvariant()).ToArray();
        var now = time.GetUtcNow();
        var staff = await (from membership in db.UserRoles
                           join role in db.Roles on membership.RoleId equals role.Id
                           join person in db.Users on membership.UserId equals person.Id
                           where person.Id != Actor && keys.Contains(role.NormalizedName!) &&
                               (!person.LockoutEnabled || person.LockoutEnd == null || person.LockoutEnd <= now)
                           orderby person.DisplayName, role.Name
                           select new { person.Id, person.DisplayName, Role = role.Name! }).ToListAsync(ct);
        return staff.GroupBy(x => new { x.Id, x.DisplayName }).Select(g =>
            new Recipient(g.Key.Id, g.Key.DisplayName, string.Join(", ", g.Select(x => labels[x.Role])))).ToList();
    }
}
