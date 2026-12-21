using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using WebPush;

namespace Kms.Web.School;

public sealed class JournalPushSettings(IConfiguration config)
{
    public VapidDetails? Vapid { get; } = GetVapid(config);
    public string? PublicKey => Vapid?.PublicKey;

    private static VapidDetails? GetVapid(IConfiguration config)
    {
        var subject = config["Push:Subject"];
        var publicKey = config["Push:PublicKey"];
        var privateKey = config["Push:PrivateKey"];
        if (Uri.TryCreate(subject, UriKind.Absolute, out var contact) &&
            contact.Scheme is "mailto" or "https" &&
            JournalPushSubscriptions.ValidKey(publicKey, 65, 100) &&
            JournalPushSubscriptions.ValidKey(privateKey, 32, 50))
            return new VapidDetails(subject, publicKey, privateKey);
        return null;
    }
}

public sealed class JournalPushSubscriptions(KmsDbContext db, JournalPushSettings settings)
{
    public async Task Enable(long actor, string? endpoint, string? publicKey, string? authSecret, CancellationToken ct)
    {
        if (settings.Vapid is null) throw new AttendanceFailure(503, "Web Push chưa được cấu hình.");
        if (!IsProviderEndpoint(endpoint) || !ValidKey(publicKey, 65, 100) || !ValidKey(authSecret, 16, 40))
            throw new AttendanceFailure(400, "Đăng ký Web Push không hợp lệ hoặc trình duyệt chưa được hỗ trợ.");
        var digest = Digest(endpoint!);
        var previous = await db.JournalPushDevices.SingleOrDefaultAsync(x => x.EndpointDigest == digest, ct);
        if (previous?.UserId == actor && previous.PublicKey == publicKey && previous.AuthSecret == authSecret) return;
        if (previous is not null)
        {
            // Only the browser holding the existing subscription may move it to a different signed-in account.
            if (previous.UserId != actor && (previous.PublicKey != publicKey || previous.AuthSecret != authSecret))
                throw new AttendanceFailure(409, "Trình duyệt cần tạo lại đăng ký Web Push.");
            previous.UserId = actor;
            previous.PublicKey = publicKey!;
            previous.AuthSecret = authSecret!;
        }
        else
        {
            db.JournalPushDevices.Add(new JournalPushDevice
            {
                UserId = actor, Endpoint = endpoint!, EndpointDigest = digest, PublicKey = publicKey!,
                AuthSecret = authSecret!
            });
        }
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw new AttendanceFailure(409, "Đăng ký vừa thay đổi. Hãy thử lại.");
        }
    }

    public async Task Disable(long actor, string? endpoint, CancellationToken ct)
    {
        if (!IsProviderEndpoint(endpoint)) return;
        var digest = Digest(endpoint!);
        await db.JournalPushDevices.Where(x => x.UserId == actor && x.EndpointDigest == digest).ExecuteDeleteAsync(ct);
    }

    internal static bool IsProviderEndpoint(string? endpoint)
    {
        if (endpoint is not { Length: > 0 and <= 2048 } ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo.Length > 0 || uri.Fragment.Length > 0 || uri.AbsolutePath == "/")
            return false;
        var host = uri.IdnHost;
        return host is "fcm.googleapis.com" or "updates.push.services.mozilla.com" or "web.push.apple.com" ||
            host.EndsWith(".notify.windows.com", StringComparison.Ordinal);
    }

    internal static bool ValidKey(string? value, int bytes, int limit)
    {
        if (value is not { Length: > 0 } || value.Length > limit ||
            !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) return false;
        try { return WebEncoders.Base64UrlDecode(value).Length == bytes; }
        catch (FormatException) { return false; }
    }

    private static string Digest(string endpoint) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));
}

public sealed class JournalPushWorker(IServiceScopeFactory services, JournalPushSettings settings,
    IHttpClientFactory clients, TimeProvider clock, ILogger<JournalPushWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (settings.Vapid is not { } vapid) return;
        using var http = clients.CreateClient("journal-push");
        using var push = new WebPushClient(http);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(4));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<KmsDbContext>();
                var now = clock.GetUtcNow().UtcDateTime;
                var due = await db.JournalPushDeliveries.AsNoTracking().Where(x => x.NextAttemptAtUtc <= now)
                    .OrderBy(x => x.NextAttemptAtUtc).ThenBy(x => x.Id).Take(24).Select(x => x.Id).ToListAsync(ct);
                foreach (var id in due)
                    await Deliver(db, id, now, push, vapid, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Could not process journal web push. Error type: {Type}", ex.GetType().Name);
            }
        }
    }

    private async Task Deliver(KmsDbContext db, long id, DateTime now,
        WebPushClient push, VapidDetails vapid, CancellationToken ct)
    {
        var current = db.JournalPushDeliveries.Where(x => x.Id == id && x.NextAttemptAtUtc <= now);
        // Claim one event for this worker. Retry after the lease if the process crashes during delivery.
        var claimed = await current.ExecuteUpdateAsync(x => x.SetProperty(job => job.NextAttemptAtUtc, now.AddMinutes(3)), ct);
        if (claimed == 0) return;
        var job = await (from item in db.JournalPushDeliveries
                         join target in db.JournalPushDevices on item.DeviceId equals target.Id
                         where item.Id == id
                         select new { Device = target, item.NotificationId, item.Notification.RecipientId })
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (job is null) return;
        var device = job.Device;
        var delivery = db.JournalPushDeliveries.Where(x => x.Id == id);
        if (job.RecipientId != device.UserId)
        {
            await delivery.ExecuteDeleteAsync(ct);
            return;
        }
        if (!JournalPushSubscriptions.IsProviderEndpoint(device.Endpoint))
        {
            await DeleteDevice(db, device, ct);
            return;
        }
        try
        {
            // The OS notification stays generic. Content is fetched only from the signed-in journal.
            var payload = JsonSerializer.Serialize(new { id = job.NotificationId });
            await push.SendNotificationAsync(new PushSubscription(device.Endpoint, device.PublicKey, device.AuthSecret),
                payload, vapid, ct);
            await delivery.ExecuteDeleteAsync(ct);
        }
        catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
        {
            await DeleteDevice(db, device, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Journal web push delivery will retry. Error type: {Type}", ex.GetType().Name);
        }
    }

    private static Task<int> DeleteDevice(KmsDbContext db, JournalPushDevice device, CancellationToken ct) =>
        db.JournalPushDevices.Where(x => x.Id == device.Id && x.UserId == device.UserId &&
            x.PublicKey == device.PublicKey && x.AuthSecret == device.AuthSecret).ExecuteDeleteAsync(ct);
}
