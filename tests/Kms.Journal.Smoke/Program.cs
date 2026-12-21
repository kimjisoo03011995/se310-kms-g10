using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using WebPush;

var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Kms")
    ?? throw new InvalidOperationException("Configure ConnectionStrings__Kms.");
var options = new DbContextOptionsBuilder<KmsDbContext>().UseMySQL(connection).Options;
await using var db = new KmsDbContext(options);
if (!db.Database.GetDbConnection().Database.EndsWith("_ci", StringComparison.Ordinal))
    throw new InvalidOperationException("A disposable MySQL database ending in _ci is required.");

var day = new DateOnly(2026, 12, 21);
var clock = new FixedClock(AttendanceScope.UtcAt(day, new TimeOnly(9, 0)));
var keys = VapidHelper.GenerateVapidKeys();
var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["Push:Subject"] = "mailto:journal-test@example.com",
    ["Push:PublicKey"] = keys.PublicKey,
    ["Push:PrivateKey"] = keys.PrivateKey
}).Build();
var settings = new JournalPushSettings(config);
var schoolYear = new SchoolYear { Code = "JRN-CI-26", StartsOn = day.AddDays(-100), EndsOn = day.AddDays(100) };
var group = new AgeGroup { Code = "JRN", Name = "Nhóm thử", MinimumCompletedMonths = 36, MaximumCompletedMonths = 47, CapacityLimit = 20 };
var teacher = Account("jrn-teacher");
var guardian = Account("jrn-guardian");
var unrelated = Account("jrn-unrelated");
var student = new Student { Code = "JRN-CI-01", FullName = "Trẻ mẫu", DateOfBirth = day.AddYears(-3), Sex = ChildSex.Female };
db.AddRange(schoolYear, group, teacher, guardian, unrelated, student);
await db.SaveChangesAsync();
var room = new Classroom { Code = "JRN-01", Name = "Lớp thử nhật ký", SchoolYearId = schoolYear.Id, AgeGroupId = group.Id, Capacity = 20 };
db.Classrooms.Add(room);
await db.SaveChangesAsync();
db.AddRange(
    new StudentPlacement { StudentId = student.Id, ClassroomId = room.Id, StartsOn = day, ApprovedById = teacher.Id },
    new ClassAssignment { ClassroomId = room.Id, StaffUserId = teacher.Id, StartsOn = day, Role = ClassStaffRole.LeadTeacher },
    new GuardianStudent { GuardianUserId = guardian.Id, StudentId = student.Id, Relationship = "Phụ huynh" });
await db.SaveChangesAsync();

var subscriptions = new JournalPushSubscriptions(db, settings);
const string guardianEndpoint = "https://fcm.googleapis.com/fcm/send/kms-fixture-guardian";
const string unrelatedEndpoint = "https://fcm.googleapis.com/fcm/send/kms-fixture-unrelated";
var clientKey = VapidHelper.GenerateVapidKeys().PublicKey;
var auth = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
await subscriptions.Enable(guardian.Id, guardianEndpoint, clientKey, auth, default);
await subscriptions.Enable(guardian.Id, guardianEndpoint, clientKey, auth, default);
await subscriptions.Enable(unrelated.Id, unrelatedEndpoint, clientKey, auth, default);
await subscriptions.Disable(unrelated.Id, guardianEndpoint, default);
Assert(await db.JournalPushDevices.CountAsync(x => x.UserId == guardian.Id) == 1, "A different user cannot disable the guardian's device.");

var folder = Directory.CreateTempSubdirectory("kms-journal-ci-");
try
{
    var scope = new AttendanceScope(db, clock, config);
    var journal = new JournalService(db, scope, new TestEnvironment(folder.FullName));
    await journal.Publish(teacher.Id, student.Id, day, "Suất ăn mẫu", null, null, null, null, false, default);
    await journal.Publish(teacher.Id, student.Id, day, null, null, null, null, "Ghi chú mẫu", true, default);
    await journal.Publish(teacher.Id, student.Id, day, null, null, null, null, "Ghi chú cập nhật", true, default);
    var daily = await db.DailyJournals.SingleAsync(x => x.StudentId == student.Id);
    Assert(await db.JournalPushDeliveries.CountAsync(x => x.Notification.RecipientId == guardian.Id) == 1,
        "One urgent alert per entitled device.");

    var bytes = "%PDF-1.7 %%EOF"u8.ToArray();
    using var stream = new MemoryStream(bytes);
    await journal.AddAttachment(teacher.Id, daily.Id, new FormFile(stream, 0, bytes.Length, "attachment", "sample.pdf"), default);
    var link = await db.JournalAttachments.SingleAsync(x => x.DailyJournalId == daily.Id);
    var file = await journal.ReadAttachment(guardian.Id, daily.Id, link.StoredFileId, default);
    Assert(file is not null && (await File.ReadAllBytesAsync(file.Value.Path)).SequenceEqual(bytes),
        "The intended guardian can download the attachment.");
    Assert(await journal.ReadAttachment(unrelated.Id, daily.Id, link.StoredFileId, default) is null,
        "An unrelated account cannot download the attachment.");

    using var relay = new TestRelay();
    using var transport = new HttpClient(relay);
    await using var services = new ServiceCollection().AddDbContext<KmsDbContext>(x => x.UseMySQL(connection)).BuildServiceProvider();
    using var worker = new JournalPushWorker(services.GetRequiredService<IServiceScopeFactory>(), settings,
        new TestClientFactory(transport), clock, NullLogger<JournalPushWorker>.Instance);
    await worker.StartAsync(default);
    try
    {
        await WaitUntil(async () => !await db.JournalPushDeliveries.AnyAsync(x => x.Notification.RecipientId == guardian.Id));
        Assert(relay.Recipients.ToArray() is [guardianEndpoint], "The relay only received the intended device request.");
        await journal.Send(teacher.Id, student.Id, guardian.Id, "Tin nhắn mẫu", default);
        await WaitUntil(async () => !await db.JournalPushDevices.AnyAsync(x => x.UserId == guardian.Id));
        Assert(relay.Recipients.ToArray() is [guardianEndpoint, guardianEndpoint] &&
            await db.JournalPushDevices.AnyAsync(x => x.UserId == unrelated.Id), "A gone endpoint does not affect another account.");
    }
    finally { await worker.StopAsync(default); }
    Console.WriteLine("Journal attachment, authorized Web Push outbox and expired registration checks passed.");
}
finally { folder.Delete(true); }

static KmsUser Account(string login) =>
    new() { UserName = login, NormalizedUserName = login.ToUpperInvariant(), DisplayName = login };

static async Task WaitUntil(Func<Task<bool>> condition)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
    while (!await condition()) await Task.Delay(200, timeout.Token);
}

static void Assert(bool condition, string reason)
{
    if (!condition) throw new InvalidOperationException(reason);
}

sealed class FixedClock(DateTime utc) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(utc);
}

sealed class TestClientFactory(HttpClient client) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => client;
}

sealed class TestRelay : HttpMessageHandler
{
    public ConcurrentQueue<string> Recipients { get; } = new();
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Content is null || (await request.Content.ReadAsByteArrayAsync(ct)).Length == 0)
            throw new InvalidOperationException("Web Push payload was empty.");
        Recipients.Enqueue(request.RequestUri!.AbsoluteUri);
        return new HttpResponseMessage(Recipients.Count == 1 ? HttpStatusCode.Created : HttpStatusCode.Gone);
    }
}

sealed class TestEnvironment(string path) : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "Kms.Journal.Smoke";
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = path;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string WebRootPath { get; set; } = path;
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
}
