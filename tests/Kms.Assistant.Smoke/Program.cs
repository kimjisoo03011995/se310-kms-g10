using Kms.Web.Assistant;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

var clock = new FakeClock(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
var options = new AssistantOptions
{
    ApiKey = "smoke-test-placeholder",
    Model = "fake-model",
    SessionTtl = TimeSpan.FromMinutes(30),
    RequestTimeout = TimeSpan.FromMilliseconds(200),
    MaxMessageLength = 500
};

var fakeModel = new FakePolicyChatClient();
using var client = new ChatClientBuilder(fakeModel).UseFunctionInvocation().Build();
var tools = new KmsPolicyTools(NullLogger<KmsPolicyTools>.Instance);
var store = new AssistantSessionStore(clock, options);
var service = new AssistantService(options, store, tools, client, NullLogger<AssistantService>.Instance);

// 1. Input validation and auth guards
await ExpectFailure(401, () => service.AskAsync(0, "Xin chào", default), "Anonymous user must be rejected.");
await ExpectFailure(400, () => service.AskAsync(1, "   ", default), "Empty question must be rejected.");
await ExpectFailure(400, () => service.AskAsync(1, new string('a', 501), default), "Oversized question must be rejected.");

// 2. Personal record / business action requests must be refused locally (0 calls to model)
var callsBeforeGuard = fakeModel.CallCount;
var restrictedCamera = await service.AskAsync(101, "Duyệt camera và tải clip giúp tôi", default);
Assert(!restrictedCamera.IsFallback, "Restricted action guidance is intentional, not an outage fallback.");
Assert(restrictedCamera.ToolsCalled.Count == 0, "Restricted action must not invoke model tools.");
Assert(restrictedCamera.References.Any(x => x.Url == "/camera"), "Restricted camera request must point to /camera.");
Assert(fakeModel.CallCount == callsBeforeGuard, "Restricted action must never be forwarded to the external model.");

var restrictedPii = await service.AskAsync(101, "Xem hồ sơ cá nhân CCCD 079205001234", default);
Assert(restrictedPii.References.Count >= 4, "Personal record refusal must provide KMS page links.");
Assert(fakeModel.CallCount == callsBeforeGuard, "Personal record query must never reach the external model.");

// 3. Two-turn pickup conversation with tool invocation, session context, and reference continuity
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

// 4. PII embedded in a policy question must be scrubbed before reaching IChatClient
var piiQuestion = await service.AskAsync(101, "Tôi ở mail phuhuynh@example.com số 0909123456 muốn hỏi quy trình đón hộ", default);
Assert(!piiQuestion.IsFallback, "Scrubbed policy question should still succeed.");
Assert(fakeModel.LastUserHistory.All(x => !x.Contains("phuhuynh@example.com", StringComparison.OrdinalIgnoreCase) &&
                                          !x.Contains("0909123456", StringComparison.Ordinal)),
    "Email and phone/ID digits must be scrubbed before sending to the model.");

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
var afterReset = await service.AskAsync(101, "Xin chào lại", default);
Assert(!afterReset.SessionReset, "Explicit reset creates a clean session.");
Assert(!fakeModel.LastUserHistory.Any(x => x.Contains("đón bé", StringComparison.Ordinal)),
    "User A history must be cleared after ResetSession.");

await service.AskAsync(202, "Còn hạn lưu thì sao?", default);
Assert(fakeModel.LastUserHistory.Any(x => x.Contains("camera", StringComparison.OrdinalIgnoreCase)),
    "Resetting User A must not clear User B's session.");

// 7. Session expiration using TimeProvider
clock.Advance(TimeSpan.FromMinutes(31));
var expiredTurn = await service.AskAsync(202, "Hỏi lại sau khi hết hạn", default);
Assert(expiredTurn.SessionReset, "Expired session must report SessionReset = true.");
Assert(!fakeModel.LastUserHistory.Any(x => x.Contains("camera", StringComparison.OrdinalIgnoreCase)),
    "Expired session must not carry stale history.");

// 8. Model outage and timeout fallbacks keep KMS healthy with guide links
fakeModel.ThrowOnNextCall = true;
var failureFallback = await service.AskAsync(202, "Tôi muốn nhờ đón hộ", default);
Assert(failureFallback.IsFallback, "Model outage must return fallback.");
Assert(failureFallback.References.Any(x => x.Url == "/attend") &&
       failureFallback.References.Any(x => x.Url == "/hoc-phi") &&
       failureFallback.References.Any(x => x.Url == "/camera"),
    "Fallback must include guide links.");

fakeModel.DelayOnNextCall = TimeSpan.FromSeconds(2);
var timeoutFallback = await service.AskAsync(202, "Hỏi khi model quá thời gian chờ", default);
Assert(timeoutFallback.IsFallback, "Model timeout must return fallback.");
Assert(timeoutFallback.References.Count >= 4, "Timeout fallback must include guide links.");

// 9. Missing API key fallback (null IChatClient)
var unconfigured = new AssistantService(
    new AssistantOptions { ApiKey = null },
    new AssistantSessionStore(clock, new AssistantOptions()),
    tools,
    chatClient: null,
    NullLogger<AssistantService>.Instance);
Assert(!unconfigured.IsModelAvailable, "Unconfigured assistant must report IsModelAvailable = false.");
var missingKeyFallback = await unconfigured.AskAsync(303, "Cách gửi đơn camera?", default);
Assert(missingKeyFallback.IsFallback, "Missing API key must return fallback.");
Assert(missingKeyFallback.References.Count >= 4, "Missing API key fallback must return guide links.");

Console.WriteLine("Assistant policy tool, PII guard, MAF session isolation, TTL expiry, timeout, and fallback checks passed.");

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

sealed class FakePolicyChatClient : IChatClient
{
    public int CallCount { get; private set; }
    public bool ThrowOnNextCall { get; set; }
    public TimeSpan? DelayOnNextCall { get; set; }
    public List<string> LastUserHistory { get; private set; } = [];

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        CallCount++;

        if (DelayOnNextCall is { } delay)
        {
            DelayOnNextCall = null;
            await Task.Delay(delay, cancellationToken);
        }

        if (ThrowOnNextCall)
        {
            ThrowOnNextCall = false;
            throw new HttpRequestException("Simulated upstream model outage.");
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
