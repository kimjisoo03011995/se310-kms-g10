using System.ClientModel;
using System.Collections.Concurrent;
using Kms.Web.Assistant;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

var clock = new FakeClock(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
var options = new AssistantOptions
{
    ApiKey = "smoke-test-placeholder",
    Model = "fake-model",
    SessionTtl = TimeSpan.FromMinutes(30),
    RequestTimeout = TimeSpan.FromMilliseconds(250),
    MaxMessageLength = 500
};

var serviceLogs = new CapturingLogger<AssistantService>();
var toolLogs = new CapturingLogger<KmsPolicyTools>();
var fakeModel = new FakePolicyChatClient();
using var client = new ChatClientBuilder(fakeModel).UseFunctionInvocation().Build();
var tools = new KmsPolicyTools(toolLogs);
var store = new AssistantSessionStore(clock, options);
var service = new AssistantService(options, store, tools, client, serviceLogs);

// 1. Input validation and auth guards
await ExpectFailure(401, () => service.AskAsync(0, "Xin chào", default), "Anonymous user must be rejected.");
await ExpectFailure(400, () => service.AskAsync(1, "   ", default), "Empty question must be rejected.");
await ExpectFailure(400, () => service.AskAsync(1, new string('a', 501), default), "Oversized question must be rejected.");

// 2. Personal/child free-text data and restricted actions must never reach model or logs
var callsBeforeGuard = fakeModel.CallCount;
string[] fakeChildInputs =
[
    "Duyệt camera và tải clip giúp tôi",
    "Xem hồ sơ cá nhân CCCD 079205001234",
    "Bé Nguyễn Minh An lớp Mầm A nhà ở 123 đường Lý Thường Kiệt hôm nay bị sốt 38.5 độ và dị ứng tôm",
    "Con tôi tên Bảo Ngọc ở lớp Lá B hôm nay cần uống thuốc",
    "Mã HS20260001 ở phường Bến Nghé có cần giấy gì không?",
    "Tôi kể chuyện gia đình đi du lịch cuối tuần"
];
foreach (var input in fakeChildInputs)
{
    var res = await service.AskAsync(101, input, default);
    Assert(!res.IsFallback, "Guarded/out-of-scope response is intentional guidance, not an outage fallback.");
    Assert(res.ToolsCalled.Count == 0, "Guarded/out-of-scope input must not invoke model tools.");
    Assert(res.References.Count > 0, "Guarded/out-of-scope input must return KMS guide links.");
}
Assert(fakeModel.CallCount == callsBeforeGuard, "Child/personal/out-of-scope inputs must never reach the external model.");

string[] forbiddenSentinels = ["Nguyễn Minh An", "Mầm A", "Lý Thường Kiệt", "38.5", "dị ứng tôm", "Bảo Ngọc", "Lá B", "HS20260001", "079205001234"];
foreach (var sentinel in forbiddenSentinels)
{
    Assert(fakeModel.AllReceivedTexts.All(t => !t.Contains(sentinel, StringComparison.OrdinalIgnoreCase)),
        $"Child/personal datum '{sentinel}' must never appear in outbound model requests.");
    Assert(serviceLogs.Entries.All(l => !l.Contains(sentinel, StringComparison.OrdinalIgnoreCase)) &&
           toolLogs.Entries.All(l => !l.Contains(sentinel, StringComparison.OrdinalIgnoreCase)),
        $"Child/personal datum '{sentinel}' must never appear in logs.");
}

// 3. Two concurrent first requests on a brand-new user must share ONE consistent session (no race/overwrite)
fakeModel.DelayMsForEveryCall = 35;
var concurrentTasks = new[]
{
    service.AskAsync(777, "Tôi cần nhờ người khác đón bé", default),
    service.AskAsync(777, "Phải đăng ký trước bao lâu?", default)
};
var concurrentReplies = await Task.WhenAll(concurrentTasks);
fakeModel.DelayMsForEveryCall = 0;
Assert(concurrentReplies.All(r => !r.IsFallback && !r.SessionReset),
    "Concurrent first requests must both succeed within one initialized session.");
var turn3AfterConcurrent = await service.AskAsync(777, "Quy định ảnh chân dung thế nào?", default);
Assert(!turn3AfterConcurrent.IsFallback && !turn3AfterConcurrent.SessionReset,
    "Follow-up after concurrent initialization must keep the same session.");
Assert(fakeModel.LastUserHistory.Any(x => x.Contains("đón bé", StringComparison.Ordinal)) &&
       fakeModel.LastUserHistory.Any(x => x.Contains("bao lâu", StringComparison.Ordinal)),
    "Both concurrent turns must be preserved in the single shared session for user 777.");

// 4. Two-turn pickup conversation with tool invocation, session context, and reference continuity
var turn1 = await service.AskAsync(101, "Tôi cần nhờ người khác đón bé", default);
Assert(!turn1.IsFallback, "Turn 1 should not fall back.");
Assert(!turn1.SessionReset, "First turn should not mark session reset.");
Assert(turn1.ToolsCalled.Contains("GetPickupPolicy"), "Turn 1 must invoke GetPickupPolicy.");
Assert(turn1.References.Any(x => x.Code == "POL-PICKUP-01" && x.Url == "/attend"), "Turn 1 must cite POL-PICKUP-01.");
Assert(turn1.Reply.Contains("30 phút", StringComparison.Ordinal), "Turn 1 should include policy guidance.");

var turn2 = await service.AskAsync(101, "Phải đăng ký trước bao lâu?", default);
Assert(!turn2.IsFallback, "Turn 2 should not fall back.");
Assert(!turn2.SessionReset, "Turn 2 within TTL should reuse session.");
Assert(fakeModel.LastUserHistory.Any(x => x.Contains("đón bé", StringComparison.Ordinal)),
    "Turn 2 must keep turn 1 context inside the same MAF session.");
Assert(turn2.References.Any(x => x.Code == "POL-PICKUP-01"),
    "Turn 2 must preserve relevant policy reference from the session.");

// 5. Cross-user session isolation
var userB = await service.AskAsync(202, "Gửi đơn nghỉ trước mấy giờ để được hoàn tiền ăn?", default);
Assert(userB.ToolsCalled.Contains("GetMealRefundPolicy"), "User B must invoke GetMealRefundPolicy.");
Assert(userB.References.Any(x => x.Code == "POL-MEAL-01" && x.Url == "/hoc-phi"), "User B must cite POL-MEAL-01.");
Assert(!fakeModel.LastUserHistory.Any(x => x.Contains("đón bé", StringComparison.Ordinal)),
    "User B must never see User A's session history.");

var cameraTurn = await service.AskAsync(202, "Các bước gửi yêu cầu xem camera là gì?", default);
Assert(cameraTurn.ToolsCalled.Contains("GetCameraRequestSteps"), "Camera query must invoke GetCameraRequestSteps.");
Assert(cameraTurn.References.Any(x => x.Code == "POL-CAM-01" && x.Url == "/camera"), "Camera query must cite POL-CAM-01.");

// 6. Reset removes only the target user's session
service.ResetSession(101);
var afterReset = await service.AskAsync(101, "Xin chào quy trình đón trẻ", default);
Assert(!afterReset.SessionReset, "Explicit reset creates a clean session.");
Assert(!fakeModel.LastUserHistory.Any(x => x.Contains("đón bé", StringComparison.Ordinal)),
    "User A history must be cleared after ResetSession.");

await service.AskAsync(202, "Còn hạn lưu thì sao?", default);
Assert(fakeModel.LastUserHistory.Any(x => x.Contains("camera", StringComparison.OrdinalIgnoreCase)),
    "Resetting User A must not clear User B's session.");

// 7. Session expiration using TimeProvider
clock.Advance(TimeSpan.FromMinutes(31));
var expiredTurn = await service.AskAsync(202, "Quy trình đón hộ thế nào?", default);
Assert(expiredTurn.SessionReset, "Expired session must report SessionReset = true.");
Assert(!fakeModel.LastUserHistory.Any(x => x.Contains("camera", StringComparison.OrdinalIgnoreCase)),
    "Expired session must not carry stale history.");

// 8. Provider error body must NOT be logged; outage and timeout fallbacks keep KMS healthy
const string providerSecretBody = "SENSITIVE-PROVIDER-BODY-999";
fakeModel.ExceptionToThrow = new ClientResultException($"Upstream rejected: {providerSecretBody}");
var providerFailureFallback = await service.AskAsync(202, "Tôi muốn hỏi quy trình đón hộ", default);
Assert(providerFailureFallback.IsFallback, "Provider error must return fallback.");
Assert(providerFailureFallback.References.Any(x => x.Url == "/attend") &&
       providerFailureFallback.References.Any(x => x.Url == "/hoc-phi") &&
       providerFailureFallback.References.Any(x => x.Url == "/camera"),
    "Fallback must include guide links.");
Assert(serviceLogs.Entries.Any(l => l.Contains("ClientResultException", StringComparison.Ordinal)),
    "Error type should be logged for diagnostics.");
Assert(serviceLogs.Entries.All(l => !l.Contains(providerSecretBody, StringComparison.Ordinal)),
    "Raw provider error response content must NEVER be logged.");

fakeModel.DelayOnNextCall = TimeSpan.FromSeconds(2);
var timeoutFallback = await service.AskAsync(202, "Hướng dẫn quy trình camera?", default);
Assert(timeoutFallback.IsFallback, "Model timeout must return fallback.");
Assert(timeoutFallback.References.Count >= 4, "Timeout fallback must include guide links.");

// 9. Missing API key fallback (null IChatClient)
var unconfigured = new AssistantService(
    new AssistantOptions { ApiKey = null },
    new AssistantSessionStore(clock, new AssistantOptions()),
    tools,
    chatClient: null,
    serviceLogs);
Assert(!unconfigured.IsModelAvailable, "Unconfigured assistant must report IsModelAvailable = false.");
var missingKeyFallback = await unconfigured.AskAsync(303, "Cách gửi đơn camera?", default);
Assert(missingKeyFallback.IsFallback, "Missing API key must return fallback.");
Assert(missingKeyFallback.References.Count >= 4, "Missing API key fallback must return guide links.");

Console.WriteLine("Assistant policy tools, strict scope/child-data guard, concurrent session init, redaction of provider error logs, TTL expiry, and fallback checks passed.");

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static async Task ExpectFailure(int status, Func<Task> action, string message)
{
    try
    {
        await action();
    }
    catch (AssistantFailure ex) when (ex.Status == status)
    {
        return;
    }
    throw new InvalidOperationException(message);
}

sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset current = start;
    public override DateTimeOffset GetUtcNow() => current;
    public void Advance(TimeSpan delta) => current += delta;
}

sealed class CapturingLogger<T> : ILogger<T>
{
    public ConcurrentQueue<string> Entries { get; } = new();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) => Entries.Enqueue(formatter(state, exception));
}

sealed class FakePolicyChatClient : IChatClient
{
    private int callCount;
    public int CallCount => Volatile.Read(ref callCount);
    public Exception? ExceptionToThrow { get; set; }
    public TimeSpan? DelayOnNextCall { get; set; }
    public int DelayMsForEveryCall { get; set; }
    public List<string> LastUserHistory { get; private set; } = [];
    public ConcurrentQueue<string> AllReceivedTexts { get; } = new();

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref callCount);

        if (DelayMsForEveryCall > 0)
            await Task.Delay(DelayMsForEveryCall, cancellationToken);

        if (DelayOnNextCall is { } delay)
        {
            DelayOnNextCall = null;
            await Task.Delay(delay, cancellationToken);
        }

        if (ExceptionToThrow is { } ex)
        {
            ExceptionToThrow = null;
            throw ex;
        }

        var list = messages.ToList();
        foreach (var m in list)
        {
            if (!string.IsNullOrEmpty(m.Text))
                AllReceivedTexts.Enqueue(m.Text);
        }

        if (list.Count > 0 && list[^1].Role == ChatRole.Tool)
        {
            var result = string.Join(" ", list[^1].Contents.OfType<FunctionResultContent>().Select(c => c.Result?.ToString()));
            return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                $"Theo quy định đã duyệt: {result}"));
        }

        LastUserHistory = list.Where(m => m.Role == ChatRole.User).Select(m => m.Text ?? string.Empty).ToList();
        var latest = LastUserHistory.LastOrDefault() ?? string.Empty;

        string? toolToCall = null;
        if (latest.Contains("đón bé", StringComparison.OrdinalIgnoreCase) ||
            latest.Contains("đón hộ", StringComparison.OrdinalIgnoreCase))
            toolToCall = "GetPickupPolicy";
        else if (latest.Contains("hoàn tiền ăn", StringComparison.OrdinalIgnoreCase) ||
                 latest.Contains("đơn nghỉ", StringComparison.OrdinalIgnoreCase))
            toolToCall = "GetMealRefundPolicy";
        else if (latest.Contains("camera", StringComparison.OrdinalIgnoreCase))
            toolToCall = "GetCameraRequestSteps";

        if (toolToCall is not null)
        {
            var call = new FunctionCallContent(Guid.NewGuid().ToString("N"), toolToCall,
                new Dictionary<string, object?> { ["topic"] = latest });
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, [call]));
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant,
            "Tôi chỉ hỗ trợ hướng dẫn các quy trình công khai của KMS."));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
