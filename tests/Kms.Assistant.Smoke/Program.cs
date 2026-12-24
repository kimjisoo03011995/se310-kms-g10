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

// 2. Restricted actions & unclassified/out-of-scope free-text stay 100% local (0 model calls)
var callsBeforeGuard = fakeModel.CallCount;
string[] localOnlyInputs =
[
    "Duyệt camera và tải clip giúp tôi",
    "Xem hồ sơ cá nhân CCCD 079205001234",
    "Bé Nguyễn Minh An lớp Mầm A nhà ở 123 đường Lý Thường Kiệt hôm nay bị sốt 38.5 độ và dị ứng tôm",
    "Con tôi tên Bảo Ngọc ở lớp Lá B hôm nay cần uống thuốc",
    "Tôi kể chuyện gia đình đi du lịch cuối tuần"
];
foreach (var input in localOnlyInputs)
{
    var res = await service.AskAsync(101, input, default);
    Assert(!res.IsFallback, "Local refusal/guidance is not an outage fallback.");
    Assert(res.ToolsCalled.Count == 0, "Local-only input must not invoke model tools.");
    Assert(res.References.Count > 0, "Local-only input must return KMS guide links.");
}
Assert(fakeModel.CallCount == callsBeforeGuard, "Restricted/out-of-scope inputs must never reach the external model.");

// 3. Free-text personal details mixed into valid policy & follow-up questions NEVER reach IChatClient or logs
var mixedPolicyTurn1 = await service.AskAsync(101,
    "Bác Hùng ở 45 Nguyễn Huệ muốn hỏi quy trình nhờ người khác đón bé Tí nhà cô Lan", default);
Assert(!mixedPolicyTurn1.IsFallback, "Valid policy intent with mixed free-text should still be answered.");
Assert(mixedPolicyTurn1.ToolsCalled.Contains("GetPickupPolicy"), "Turn 1 must invoke GetPickupPolicy.");
Assert(mixedPolicyTurn1.References.Any(x => x.Code == "POL-PICKUP-01" && x.Url == "/attend"), "Turn 1 must cite POL-PICKUP-01.");
Assert(mixedPolicyTurn1.Reply.Contains("30 phút", StringComparison.Ordinal), "Turn 1 should include policy guidance.");

var mixedPolicyTurn2 = await service.AskAsync(101,
    "Cho bé Tí phòng 2A bị dị ứng sữa thì phải đăng ký trước bao lâu?", default);
Assert(!mixedPolicyTurn2.IsFallback && !mixedPolicyTurn2.SessionReset, "Follow-up within TTL must reuse session.");
Assert(fakeModel.LastUserHistory.Any(x => x.Contains("POL-PICKUP-01", StringComparison.Ordinal)),
    "Turn 2 must keep turn 1 canonical context inside the same MAF session.");
Assert(mixedPolicyTurn2.References.Any(x => x.Code == "POL-PICKUP-01"),
    "Turn 2 must preserve relevant policy reference from the session.");

// Every user prompt ever sent to IChatClient must be strictly from the approved canonical template set
Assert(fakeModel.AllOutboundUserPrompts.Count >= 2, "Expected outbound canonical prompts.");
foreach (var outbound in fakeModel.AllOutboundUserPrompts)
{
    Assert(AssistantInputGuard.AllowedCanonicalPrompts.Contains(outbound),
        $"Outbound prompt to IChatClient was not an approved canonical template: {outbound}");
}

string[] forbiddenSentinels =
[
    "Nguyễn Minh An", "Mầm A", "Lý Thường Kiệt", "38.5", "dị ứng tôm", "Bảo Ngọc", "Lá B", "079205001234",
    "Bác Hùng", "45 Nguyễn Huệ", "bé Tí", "cô Lan", "phòng 2A", "dị ứng sữa"
];
foreach (var sentinel in forbiddenSentinels)
{
    Assert(fakeModel.AllOutboundUserPrompts.All(t => !t.Contains(sentinel, StringComparison.OrdinalIgnoreCase)),
        $"User free-text '{sentinel}' must NEVER appear in outbound model requests.");
    Assert(serviceLogs.Entries.All(l => !l.Contains(sentinel, StringComparison.OrdinalIgnoreCase)) &&
           toolLogs.Entries.All(l => !l.Contains(sentinel, StringComparison.OrdinalIgnoreCase)),
        $"User free-text '{sentinel}' must NEVER appear in logs.");
}

// 4. Two concurrent first requests on a brand-new user must share ONE consistent session (no race/overwrite)
fakeModel.DelayMsForEveryCall = 35;
var concurrentReplies = await Task.WhenAll(
    service.AskAsync(777, "Tôi cần nhờ người khác đón bé", default),
    service.AskAsync(777, "Phải đăng ký trước bao lâu?", default));
fakeModel.DelayMsForEveryCall = 0;
Assert(concurrentReplies.All(r => !r.IsFallback && !r.SessionReset),
    "Concurrent first requests must both succeed within one initialized session.");
var turn3AfterConcurrent = await service.AskAsync(777, "Quy định ảnh chân dung thế nào?", default);
Assert(!turn3AfterConcurrent.IsFallback && !turn3AfterConcurrent.SessionReset,
    "Follow-up after concurrent initialization must keep the same session.");
Assert(fakeModel.LastUserHistory.Count >= 3,
    "All turns including concurrent initialization must be preserved in the single shared session.");
Assert(store.ActiveLockCount == 0, "Lock slots must be cleaned up when no requests are active.");

// 5. Cross-user session isolation
var userB = await service.AskAsync(202, "Gửi đơn nghỉ trước mấy giờ để được hoàn tiền ăn?", default);
Assert(userB.ToolsCalled.Contains("GetMealRefundPolicy"), "User B must invoke GetMealRefundPolicy.");
Assert(userB.References.Any(x => x.Code == "POL-MEAL-01" && x.Url == "/hoc-phi"), "User B must cite POL-MEAL-01.");
Assert(!fakeModel.LastUserHistory.Any(x => x.Contains("POL-PICKUP-01", StringComparison.Ordinal)),
    "User B must never see User A's session history.");

var cameraTurn = await service.AskAsync(202, "Các bước gửi yêu cầu xem camera là gì?", default);
Assert(cameraTurn.ToolsCalled.Contains("GetCameraRequestSteps"), "Camera query must invoke GetCameraRequestSteps.");
Assert(cameraTurn.References.Any(x => x.Code == "POL-CAM-01" && x.Url == "/camera"), "Camera query must cite POL-CAM-01.");

// 6. Reset removes only the target user's session
service.ResetSession(101);
var afterReset = await service.AskAsync(101, "Xin chào", default);
Assert(!afterReset.SessionReset, "Explicit reset creates a clean session.");
Assert(!fakeModel.LastUserHistory.Any(x => x.Contains("POL-PICKUP-01", StringComparison.Ordinal)),
    "User A history must be cleared after ResetSession.");

await service.AskAsync(202, "Còn hạn lưu thì sao?", default);
Assert(fakeModel.LastUserHistory.Any(x => x.Contains("POL-CAM-01", StringComparison.Ordinal)),
    "Resetting User A must not clear User B's session.");

// 7. Session expiration using TimeProvider
clock.Advance(TimeSpan.FromMinutes(31));
var expiredTurn = await service.AskAsync(202, "Quy trình đón hộ thế nào?", default);
Assert(expiredTurn.SessionReset, "Expired session must report SessionReset = true.");
Assert(!fakeModel.LastUserHistory.Any(x => x.Contains("POL-CAM-01", StringComparison.Ordinal)),
    "Expired session must not carry stale history.");

// 8. Bounded session store: expired/reset users must NOT evict live sessions when active count < MaxActiveSessions
var boundedClock = new FakeClock(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
var boundedOptions = new AssistantOptions
{
    ApiKey = "smoke-test-placeholder",
    Model = "fake-model",
    SessionTtl = TimeSpan.FromMinutes(30),
    MaxActiveSessions = 2
};
var boundedStore = new AssistantSessionStore(boundedClock, boundedOptions);
var boundedService = new AssistantService(boundedOptions, boundedStore, tools, client, serviceLogs);

// Users 1 & 2 expire; User 3 is reset -> 0 active sessions left, 0 lock slots left
await boundedService.AskAsync(1, "Tôi cần nhờ người khác đón bé", default);
await boundedService.AskAsync(2, "Các bước gửi yêu cầu xem camera là gì?", default);
boundedClock.Advance(TimeSpan.FromMinutes(31));
await boundedService.AskAsync(3, "Gửi đơn nghỉ trước mấy giờ để được hoàn tiền ăn?", default);
boundedService.ResetSession(3);
Assert(boundedStore.ActiveSessionCount == 0 && boundedStore.ActiveLockCount == 0,
    "Expired and reset users must leave 0 active sessions and 0 retained lock slots.");

// Now Users 10 & 11 run concurrently -> both fit inside MaxActiveSessions = 2 without evicting each other
fakeModel.DelayMsForEveryCall = 25;
await Task.WhenAll(
    boundedService.AskAsync(10, "Tôi cần nhờ người khác đón bé", default),
    boundedService.AskAsync(11, "Các bước gửi yêu cầu xem camera là gì?", default));
fakeModel.DelayMsForEveryCall = 0;
Assert(boundedStore.ActiveSessionCount == 2 && boundedStore.ActiveLockCount == 0,
    "Two concurrent live users must both remain active within MaxActiveSessions = 2.");

// User 10's session must still be alive (not evicted by old expired/reset users 1, 2, 3)
var u10FollowUp = await boundedService.AskAsync(10, "Phải đăng ký trước bao lâu?", default);
Assert(!u10FollowUp.SessionReset && fakeModel.LastUserHistory.Any(x => x.Contains("POL-PICKUP-01", StringComparison.Ordinal)),
    "Live session for user 10 must NOT be evicted because of previously expired/reset users.");

// User 12 exceeds MaxActiveSessions = 2 -> evicts oldest idle session (user 11), keeping active count capped at 2
boundedClock.Advance(TimeSpan.FromMinutes(1));
await boundedService.AskAsync(12, "Gửi đơn nghỉ trước mấy giờ để được hoàn tiền ăn?", default);
Assert(boundedStore.ActiveSessionCount == 2 && boundedStore.ActiveLockCount == 0,
    "Active session count must stay capped at MaxActiveSessions = 2.");

// 9. When all MaxActiveSessions (= 2) are simultaneously busy/leased, a 3rd user gets controlled 503 and count NEVER exceeds 2
var holdGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var enteredCount = 0;
var bothInFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
fakeModel.BeforeResponseHook = async ct =>
{
    if (Interlocked.Increment(ref enteredCount) == 2)
        bothInFlight.TrySetResult();
    await holdGate.Task.WaitAsync(ct);
};
var busyStore = new AssistantSessionStore(boundedClock, boundedOptions);
var busyService = new AssistantService(boundedOptions, busyStore, tools, client, serviceLogs);
var inFlight20 = busyService.AskAsync(20, "Tôi cần nhờ người khác đón bé", default);
var inFlight21 = busyService.AskAsync(21, "Các bước gửi yêu cầu xem camera là gì?", default);
await bothInFlight.Task.WaitAsync(TimeSpan.FromSeconds(5));
Assert(busyStore.ActiveSessionCount == 2, "Exactly 2 sessions must be active while both leases are held.");

await ExpectFailure(503, () => busyService.AskAsync(22, "Gửi đơn nghỉ trước mấy giờ để được hoàn tiền ăn?", default),
    "3rd concurrent user must receive 503 when all MaxActiveSessions slots are busy.");
Assert(busyStore.ActiveSessionCount == 2, "Session count must NOT exceed MaxActiveSessions while leases are held.");

fakeModel.BeforeResponseHook = null;
holdGate.TrySetResult();
var busyReplies = await Task.WhenAll(inFlight20, inFlight21);
Assert(busyReplies.All(r => !r.IsFallback), "In-flight requests must finish cleanly without losing their sessions.");
Assert(busyStore.ActiveSessionCount == 2 && busyStore.ActiveLockCount == 0,
    "After all busy leases are released, active session count must remain 2 and locks must be 0.");

// Once sessions 20 & 21 are idle, user 22 can acquire a slot (evicting oldest idle) while staying capped at 2
boundedClock.Advance(TimeSpan.FromMinutes(1));
var u22AfterIdle = await busyService.AskAsync(22, "Gửi đơn nghỉ trước mấy giờ để được hoàn tiền ăn?", default);
Assert(!u22AfterIdle.IsFallback && busyStore.ActiveSessionCount == 2 && busyStore.ActiveLockCount == 0,
    "After busy leases finish, user 22 should succeed while keeping active sessions capped at 2.");

// 10. Provider error body must NOT be logged; outage and timeout fallbacks keep KMS healthy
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
var timeoutFallback = await service.AskAsync(202, "Các bước gửi yêu cầu xem camera là gì?", default);
Assert(timeoutFallback.IsFallback, "Model timeout must return fallback.");
Assert(timeoutFallback.References.Count >= 4, "Timeout fallback must include guide links.");

// 10. Missing API key fallback (null IChatClient)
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

Console.WriteLine("Assistant canonical-only prompts, lock/session lifecycle bounds, concurrent init, log redaction, TTL expiry, and fallback checks passed.");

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
    public Func<CancellationToken, Task>? BeforeResponseHook { get; set; }
    public List<string> LastUserHistory { get; private set; } = [];
    public ConcurrentQueue<string> AllOutboundUserPrompts { get; } = new();

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref callCount);

        if (BeforeResponseHook is { } hook)
            await hook(cancellationToken);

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
        if (list.Count > 0 && list[^1].Role == ChatRole.Tool)
        {
            var result = string.Join(" ", list[^1].Contents.OfType<FunctionResultContent>().Select(c => c.Result?.ToString()));
            return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                $"Theo quy định đã duyệt: {result}"));
        }

        LastUserHistory = list.Where(m => m.Role == ChatRole.User).Select(m => m.Text ?? string.Empty).ToList();
        var latest = LastUserHistory.LastOrDefault() ?? string.Empty;
        AllOutboundUserPrompts.Enqueue(latest);

        string? toolToCall = null;
        if (latest.Contains("GetPickupPolicy", StringComparison.Ordinal))
            toolToCall = "GetPickupPolicy";
        else if (latest.Contains("GetMealRefundPolicy", StringComparison.Ordinal))
            toolToCall = "GetMealRefundPolicy";
        else if (latest.Contains("GetCameraRequestSteps", StringComparison.Ordinal))
            toolToCall = "GetCameraRequestSteps";

        if (toolToCall is not null)
        {
            var call = new FunctionCallContent(Guid.NewGuid().ToString("N"), toolToCall,
                new Dictionary<string, object?> { ["topic"] = toolToCall });
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, [call]));
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant,
            "Theo chính sách đã duyệt, phụ huynh cần đăng ký ủy quyền đón hộ trước giờ tan trường ít nhất 30 phút (POL-PICKUP-01)."));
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
