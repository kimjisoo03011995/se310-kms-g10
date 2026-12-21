using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json.Nodes;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenAI;

namespace Kms.Web.Assistant;

public sealed class AssistantOptions
{
    public const int DefaultMaxMessageLength = 500;
    public static readonly TimeSpan DefaultSessionTtl = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(60);

    public string? ApiKey { get; set; }
    public string? Endpoint { get; set; }
    public string Model { get; set; } = "gpt-4o-mini";
    public int MaxMessageLength { get; set; } = DefaultMaxMessageLength;
    public TimeSpan SessionTtl { get; set; } = DefaultSessionTtl;
    public TimeSpan RequestTimeout { get; set; } = DefaultRequestTimeout;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    public static AssistantOptions FromConfiguration(IConfiguration config)
    {
        var apiKey = config["Assistant:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            apiKey = config["OPENAI_API_KEY"];

        var endpoint = config["Assistant:Endpoint"];
        if (string.IsNullOrWhiteSpace(endpoint))
            endpoint = config["OPENAI_BASE_URL"];

        var model = config["Assistant:Model"];
        if (string.IsNullOrWhiteSpace(model))
            model = config["OPENAI_MODEL"];
        if (string.IsNullOrWhiteSpace(model))
            model = "gpt-4o-mini";

        var ttlMinutes = config.GetValue<int?>("Assistant:SessionTtlMinutes");
        var maxLen = config.GetValue<int?>("Assistant:MaxMessageLength");

        return new AssistantOptions
        {
            ApiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim(),
            Endpoint = string.IsNullOrWhiteSpace(endpoint) ? null : endpoint.Trim(),
            Model = model.Trim(),
            SessionTtl = ttlMinutes is > 0 and <= 240 ? TimeSpan.FromMinutes(ttlMinutes.Value) : DefaultSessionTtl,
            MaxMessageLength = maxLen is >= 100 and <= 2000 ? maxLen.Value : DefaultMaxMessageLength
        };
    }

    public static IChatClient? CreateChatClient(AssistantOptions options)
    {
        if (!options.IsConfigured) return null;

        OpenAIClient openAi;
        if (!string.IsNullOrWhiteSpace(options.Endpoint))
        {
            var normalizedEndpoint = options.Endpoint.EndsWith('/') ? options.Endpoint : options.Endpoint + "/";
            if (Uri.TryCreate(normalizedEndpoint, UriKind.Absolute, out var endpointUri) &&
                endpointUri.Scheme is "https" or "http")
            {
                var clientOptions = new OpenAIClientOptions { Endpoint = endpointUri };
                if (endpointUri.Host.Equals("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase))
                    clientOptions.AddPolicy(new GeminiThoughtSignaturePolicy(), PipelinePosition.PerCall);
                openAi = new OpenAIClient(new ApiKeyCredential(options.ApiKey!), clientOptions);
            }
            else
            {
                openAi = new OpenAIClient(options.ApiKey!);
            }
        }
        else
        {
            openAi = new OpenAIClient(options.ApiKey!);
        }

        return new ChatClientBuilder(openAi.GetChatClient(options.Model).AsIChatClient())
            .UseFunctionInvocation()
            .Build();
    }
}

public sealed record AssistantReply(
    string Reply,
    bool IsFallback,
    bool SessionReset,
    IReadOnlyList<string> ToolsCalled,
    IReadOnlyList<PolicyReference> References);

public sealed class AssistantFailure(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed class AssistantService
{
    public const string SystemInstructions = """
        Bạn là Trợ lý quy trình công khai của hệ thống quản lý trường mầm non KMS (nhóm G10).
        Chỉ trả lời ngắn gọn, rõ ràng bằng tiếng Việt về quy trình đã duyệt: đón trả/đón hộ, đơn nghỉ & hoàn tiền ăn, yêu cầu xem camera nội bộ.
        Luôn gọi công cụ (GetPickupPolicy, GetMealRefundPolicy, GetCameraRequestSteps) khi câu hỏi liên quan và nêu mã mục hoặc đường dẫn hướng dẫn để người dùng tự đối chiếu.
        Bạn KHÔNG có quyền truy cập hồ sơ cá nhân, ảnh, clip, hóa đơn riêng hay thực hiện thao tác nghiệp vụ (duyệt đơn nghỉ, duyệt camera, xác nhận bàn giao, xác nhận thanh toán).
        Nếu người dùng hỏi thông tin cá nhân hoặc yêu cầu thao tác nghiệp vụ, hãy từ chối lịch sự và hướng dẫn họ mở đúng trang KMS tương ứng (/attend, /so-lien-lac, /hoc-phi, /camera).
        Nếu câu hỏi nằm ngoài các quy trình đã duyệt, hãy nói rõ giới hạn và gợi ý liên hệ nhà trường.
        """;

    private readonly AssistantOptions options;
    private readonly AssistantSessionStore sessionStore;
    private readonly AIAgent? agent;
    private readonly ILogger<AssistantService> logger;

    public AssistantService(
        AssistantOptions options,
        AssistantSessionStore sessionStore,
        KmsPolicyTools policyTools,
        IChatClient? chatClient,
        ILogger<AssistantService> logger)
    {
        this.options = options;
        this.sessionStore = sessionStore;
        this.logger = logger;

        if (chatClient is not null)
        {
            agent = chatClient.AsAIAgent(
                instructions: SystemInstructions,
                name: "KmsPolicyAssistant",
                tools: policyTools.CreateTools());
        }
    }

    public bool IsModelAvailable => agent is not null;

    public async Task<AssistantReply> AskAsync(long userId, string? rawMessage, CancellationToken ct)
    {
        if (userId <= 0)
            throw new AssistantFailure(StatusCodes.Status401Unauthorized, "Bạn cần đăng nhập để dùng trợ lý.");

        var message = rawMessage?.Trim();
        if (string.IsNullOrEmpty(message))
            throw new AssistantFailure(StatusCodes.Status400BadRequest, "Hãy nhập câu hỏi về quy trình KMS.");

        if (message.Length > options.MaxMessageLength)
            throw new AssistantFailure(StatusCodes.Status400BadRequest,
                $"Câu hỏi tối đa {options.MaxMessageLength} ký tự.");

        if (AssistantInputGuard.CheckRestrictedRequest(message) is { } guarded)
        {
            return new AssistantReply(
                Reply: guarded.Reply,
                IsFallback: false,
                SessionReset: false,
                ToolsCalled: [],
                References: guarded.References);
        }

        if (agent is null)
        {
            return BuildFallback(
                "Trợ lý AI hiện chưa được cấu hình khóa API trên máy chủ. Bạn có thể xem trực tiếp các trang hướng dẫn quy trình KMS bên dưới:",
                sessionReset: false);
        }

        var sanitized = AssistantInputGuard.SanitizeForModel(message);
        using var lease = await sessionStore.AcquireAsync(userId, agent.CreateSessionAsync, ct);
        var trace = new ToolCallTrace();

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(options.RequestTimeout);
            using var _ = KmsPolicyTools.BeginTrace(trace);

            var response = await agent.RunAsync(sanitized, lease.Session, cancellationToken: timeoutCts.Token);
            var text = response.ToString().Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                return BuildFallback(
                    "Trợ lý chưa nhận được nội dung phản hồi phù hợp. Bạn vui lòng tham khảo các trang hướng dẫn bên dưới:",
                    lease.WasReset);
            }

            if (trace.References.Count > 0)
                lease.RememberReferences(trace.References);

            var references = trace.References.Count > 0
                ? trace.References
                : lease.LastReferences.Count > 0
                    ? lease.LastReferences
                    : KmsPolicyCatalog.AllGuideLinks;

            return new AssistantReply(
                Reply: text,
                IsFallback: false,
                SessionReset: lease.WasReset,
                ToolsCalled: trace.ToolsCalled,
                References: references);
        }
        catch (ClientResultException ex) when (!ct.IsCancellationRequested)
        {
            var raw = ex.GetRawResponse()?.Content?.ToString();
            if (raw is { Length: > 300 }) raw = raw[..300];
            logger.LogWarning("Assistant model request failed. Status: {Status}. Detail: {Message}. Body: {Body}",
                ex.Status, ex.Message, raw);
            return BuildFallback(
                "Hiện chưa kết nối được mô hình AI nên trợ lý tạm chuyển sang chế độ hướng dẫn nhanh. Các chức năng KMS khác vẫn hoạt động bình thường:",
                lease.WasReset);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Assistant model request failed. Error type: {ErrorType}. Detail: {Message}",
                ex.GetType().Name, ex.Message);
            return BuildFallback(
                "Hiện chưa kết nối được mô hình AI nên trợ lý tạm chuyển sang chế độ hướng dẫn nhanh. Các chức năng KMS khác vẫn hoạt động bình thường:",
                lease.WasReset);
        }
    }

    public void ResetSession(long userId)
    {
        if (userId <= 0)
            throw new AssistantFailure(StatusCodes.Status401Unauthorized, "Bạn cần đăng nhập để thực hiện thao tác này.");
        sessionStore.Reset(userId);
    }

    private static AssistantReply BuildFallback(string message, bool sessionReset) =>
        new(
            Reply: message,
            IsFallback: true,
            SessionReset: sessionReset,
            ToolsCalled: [],
            References: KmsPolicyCatalog.AllGuideLinks);
}

internal sealed class GeminiThoughtSignaturePolicy : PipelinePolicy
{
    public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        PatchToolCalls(message);
        ProcessNext(message, pipeline, currentIndex);
    }

    public override async ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        PatchToolCalls(message);
        await ProcessNextAsync(message, pipeline, currentIndex);
    }

    private static void PatchToolCalls(PipelineMessage message)
    {
        if (message.Request.Content is null) return;
        using var buffer = new MemoryStream();
        message.Request.Content.WriteTo(buffer);
        if (JsonNode.Parse(buffer.ToArray()) is not JsonObject root ||
            root["messages"] is not JsonArray messages)
            return;

        var changed = false;
        foreach (var item in messages.OfType<JsonObject>())
        {
            if (item["tool_calls"] is not JsonArray calls) continue;
            foreach (var call in calls.OfType<JsonObject>())
            {
                if (call["extra_content"] is not null) continue;
                call["extra_content"] = new JsonObject
                {
                    ["google"] = new JsonObject { ["thought_signature"] = "skip_thought_signature_validator" }
                };
                changed = true;
            }
        }

        if (changed)
            message.Request.Content = BinaryContent.Create(BinaryData.FromString(root.ToJsonString()));
    }
}
