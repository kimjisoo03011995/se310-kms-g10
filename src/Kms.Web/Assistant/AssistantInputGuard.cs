using System.Text.RegularExpressions;

namespace Kms.Web.Assistant;

public sealed record GuardedActionResult(string Reply, IReadOnlyList<PolicyReference> References);

public static partial class AssistantInputGuard
{
    private static readonly string[] SensitiveActionKeywords =
    [
        "duyệt đơn", "từ chối đơn", "xác nhận bàn giao", "xác nhận thanh toán",
        "duyệt hồ sơ", "duyệt camera", "xóa hóa đơn", "hủy hóa đơn", "sửa điểm danh",
        "chốt suất ăn", "tải clip", "xem clip", "xem ảnh", "gửi ảnh",
        "hồ sơ cá nhân", "thông tin cá nhân", "số điện thoại của", "cccd", "cmnd",
        "căn cước", "mật khẩu", "xem hóa đơn của", "sức khỏe của bé", "nhật ký của bé"
    ];

    public static GuardedActionResult? CheckRestrictedRequest(string message)
    {
        var normalized = message.ToLowerInvariant();
        if (!SensitiveActionKeywords.Any(k => normalized.Contains(k, StringComparison.Ordinal)))
            return null;

        var refs = new List<PolicyReference>();
        if (normalized.Contains("camera", StringComparison.Ordinal) || normalized.Contains("clip", StringComparison.Ordinal))
            refs.Add(KmsPolicyCatalog.ToReference(KmsPolicyCatalog.Camera));
        if (normalized.Contains("hóa đơn", StringComparison.Ordinal) || normalized.Contains("thanh toán", StringComparison.Ordinal))
            refs.Add(KmsPolicyCatalog.ToReference(KmsPolicyCatalog.MealRefund));
        if (normalized.Contains("đón", StringComparison.Ordinal) || normalized.Contains("bàn giao", StringComparison.Ordinal) ||
            normalized.Contains("điểm danh", StringComparison.Ordinal) || normalized.Contains("suất ăn", StringComparison.Ordinal))
            refs.Add(KmsPolicyCatalog.ToReference(KmsPolicyCatalog.Pickup));
        if (normalized.Contains("nhật ký", StringComparison.Ordinal) || normalized.Contains("sức khỏe", StringComparison.Ordinal))
            refs.Add(new PolicyReference("POL-JOURNAL-01", "Sổ liên lạc và đơn nghỉ", "/so-lien-lac"));

        if (refs.Count == 0)
            refs.AddRange(KmsPolicyCatalog.AllGuideLinks);

        return new GuardedActionResult(
            Reply: "Trợ lý chỉ giải đáp quy trình công khai của KMS, không truy cập hồ sơ cá nhân, ảnh/clip hay thực hiện thao tác nghiệp vụ thay người dùng. " +
                   "Vui lòng đăng nhập đúng vai trò và thao tác trực tiếp tại các trang KMS tương ứng bên dưới:",
            References: refs);
    }

    public static string SanitizeForModel(string message)
    {
        var cleaned = EmailRegex().Replace(message, "[đã ẩn email]");
        cleaned = PhoneOrIdRegex().Replace(cleaned, "[đã ẩn số định danh]");
        return cleaned;
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?<!\d)(?:\+84|0)?\d[\d\s.-]{7,13}\d(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex PhoneOrIdRegex();
}
