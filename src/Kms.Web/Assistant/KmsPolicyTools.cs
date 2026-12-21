using System.ComponentModel;
using Microsoft.Extensions.AI;

namespace Kms.Web.Assistant;

public sealed class ToolCallTrace
{
    private readonly List<string> tools = [];
    private readonly List<PolicyReference> references = [];

    public IReadOnlyList<string> ToolsCalled => tools;
    public IReadOnlyList<PolicyReference> References => references;

    public void Record(string toolName, PolicyDocument document)
    {
        if (!tools.Contains(toolName, StringComparer.Ordinal))
            tools.Add(toolName);
        if (!references.Any(x => x.Code == document.Code))
            references.Add(KmsPolicyCatalog.ToReference(document));
    }
}

public sealed class KmsPolicyTools(ILogger<KmsPolicyTools> logger)
{
    private static readonly AsyncLocal<ToolCallTrace?> CurrentTrace = new();

    public static IDisposable BeginTrace(ToolCallTrace trace)
    {
        var previous = CurrentTrace.Value;
        CurrentTrace.Value = trace;
        return new TraceScope(previous);
    }

    public IList<AITool> CreateTools() =>
    [
        AIFunctionFactory.Create(GetPickupPolicy),
        AIFunctionFactory.Create(GetMealRefundPolicy),
        AIFunctionFactory.Create(GetCameraRequestSteps)
    ];

    [Description("Tra cứu quy trình công khai về đón trẻ, mã QR lớp, và đăng ký ủy quyền đón hộ.")]
    public string GetPickupPolicy(
        [Description("Chủ đề phụ người dùng đang hỏi, ví dụ: thoi gian dang ky, anh chan dung, qr.")] string topic = "")
    {
        return RecordAndFormat(nameof(GetPickupPolicy), KmsPolicyCatalog.Pickup);
    }

    [Description("Tra cứu chính sách công khai về đơn nghỉ phép, mốc 08:00 giờ Việt Nam và hoàn tiền ăn kỳ kế tiếp.")]
    public string GetMealRefundPolicy(
        [Description("Chủ đề phụ người dùng đang hỏi, ví dụ: truoc 08h00, don nhieu ngay, don gia.")] string topic = "")
    {
        return RecordAndFormat(nameof(GetMealRefundPolicy), KmsPolicyCatalog.MealRefund);
    }

    [Description("Tra cứu các bước gửi yêu cầu xem camera nội bộ, hạn lưu trữ NVR, duyệt đơn và lịch hẹn xem tại trường.")]
    public string GetCameraRequestSteps(
        [Description("Chủ đề phụ người dùng đang hỏi, ví dụ: han luu, thoi luong, lich hen.")] string topic = "")
    {
        return RecordAndFormat(nameof(GetCameraRequestSteps), KmsPolicyCatalog.Camera);
    }

    private string RecordAndFormat(string toolName, PolicyDocument doc)
    {
        CurrentTrace.Value?.Record(toolName, doc);
        logger.LogInformation("Assistant tool invoked: {ToolName} ({PolicyCode})", toolName, doc.Code);
        return $"[{doc.Code}] {doc.Title} (Trang: {doc.Url})\n{doc.Summary}";
    }

    private sealed class TraceScope(ToolCallTrace? previous) : IDisposable
    {
        public void Dispose() => CurrentTrace.Value = previous;
    }
}
