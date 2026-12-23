using System.Text.RegularExpressions;

namespace Kms.Web.Assistant;

public sealed record GuardedActionResult(string Reply, IReadOnlyList<PolicyReference> References);

public static partial class AssistantInputGuard
{
    private static readonly string[] RestrictedKeywords =
    [
        "duyệt đơn", "từ chối đơn", "xác nhận bàn giao", "xác nhận thanh toán",
        "duyệt hồ sơ", "duyệt camera", "xóa hóa đơn", "hủy hóa đơn", "sửa điểm danh",
        "chốt suất ăn", "tải clip", "xem clip", "xem ảnh", "gửi ảnh",
        "hồ sơ cá nhân", "thông tin cá nhân", "số điện thoại", "cccd", "cmnd",
        "căn cước", "mật khẩu", "xem hóa đơn của", "mã học sinh", "mã hs",
        "con tôi tên", "cháu tên", "tên bé", "tên con", "ngày sinh", "sinh ngày",
        "địa chỉ", "nhà ở", "số nhà", "phường ", "quận ", "tổ dân phố",
        "bị sốt", "sốt ", "độ c", "bị ho", "tiêu chảy", "dị ứng", "uống thuốc",
        "tiêm chủng", "cân nặng", "chiều cao", "bị ốm", "bị bệnh", "khám bệnh",
        "nhật ký của bé", "sức khỏe của bé"
    ];

    private static readonly string[] PublicPolicyKeywords =
    [
        "đón hộ", "đón bé", "đón trẻ", "ủy quyền", "người khác đón", "qr", "bàn giao", "tan trường", "chân dung",
        "đơn nghỉ", "nghỉ phép", "hoàn tiền ăn", "tiền ăn", "suất ăn", "08:00", "8 giờ", "8h", "học phí", "hóa đơn", "vietqr", "biên lai",
        "camera", "nvr", "hạn lưu", "trích xuất", "lịch hẹn", "xem tại trường", "biên bản", "watermark",
        "quy trình", "chính sách", "quy định", "hướng dẫn", "thủ tục", "đăng ký", "bao lâu", "mấy giờ", "xin chào", "chào", "cảm ơn"
    ];

    public static GuardedActionResult? Evaluate(string message, bool hasActiveSession)
    {
        var normalized = message.ToLowerInvariant();

        if (ContainsPersonalOrRestrictedData(message, normalized))
        {
            return new GuardedActionResult(
                Reply: "Trợ lý chỉ giải đáp quy trình công khai của KMS, không tiếp nhận hay chuyển thông tin cá nhân (tên trẻ, lớp, địa chỉ, ghi chú sức khỏe, ảnh/clip, số định danh) ra mô hình AI và không thực hiện thao tác nghiệp vụ thay người dùng. " +
                       "Vui lòng mở đúng trang KMS tương ứng bên dưới:",
                References: PickRelevantReferences(normalized));
        }

        var inPolicyScope = PublicPolicyKeywords.Any(k => normalized.Contains(k, StringComparison.Ordinal));
        var isShortFollowUp = hasActiveSession && message.Length <= 120;
        if (!inPolicyScope && !isShortFollowUp)
        {
            return new GuardedActionResult(
                Reply: "Câu hỏi nằm ngoài phạm vi quy trình công khai đã duyệt (đón hộ, đơn nghỉ & hoàn tiền ăn, yêu cầu camera). " +
                       "Bạn vui lòng đặt câu hỏi về một trong các quy trình này hoặc mở trực tiếp các trang KMS bên dưới:",
                References: KmsPolicyCatalog.AllGuideLinks);
        }

        return null;
    }

    public static string SanitizeForModel(string message)
    {
        var cleaned = EmailRegex().Replace(message, "[đã ẩn email]");
        cleaned = PhoneOrIdRegex().Replace(cleaned, "[đã ẩn số định danh]");
        return cleaned;
    }

    private static bool ContainsPersonalOrRestrictedData(string raw, string normalized) =>
        RestrictedKeywords.Any(k => normalized.Contains(k, StringComparison.Ordinal)) ||
        EmailRegex().IsMatch(raw) ||
        PhoneOrIdRegex().IsMatch(raw) ||
        RecordCodeRegex().IsMatch(raw) ||
        ChildNameRegex().IsMatch(raw) ||
        ClassroomNameRegex().IsMatch(normalized) ||
        StreetAddressRegex().IsMatch(normalized) ||
        BodyTempRegex().IsMatch(normalized);

    private static IReadOnlyList<PolicyReference> PickRelevantReferences(string normalized)
    {
        var refs = new List<PolicyReference>();
        if (normalized.Contains("camera", StringComparison.Ordinal) || normalized.Contains("clip", StringComparison.Ordinal))
            refs.Add(KmsPolicyCatalog.ToReference(KmsPolicyCatalog.Camera));
        if (normalized.Contains("hóa đơn", StringComparison.Ordinal) || normalized.Contains("thanh toán", StringComparison.Ordinal) ||
            normalized.Contains("tiền ăn", StringComparison.Ordinal))
            refs.Add(KmsPolicyCatalog.ToReference(KmsPolicyCatalog.MealRefund));
        if (normalized.Contains("đón", StringComparison.Ordinal) || normalized.Contains("bàn giao", StringComparison.Ordinal) ||
            normalized.Contains("điểm danh", StringComparison.Ordinal) || normalized.Contains("suất ăn", StringComparison.Ordinal))
            refs.Add(KmsPolicyCatalog.ToReference(KmsPolicyCatalog.Pickup));
        if (normalized.Contains("nhật ký", StringComparison.Ordinal) || normalized.Contains("sức khỏe", StringComparison.Ordinal) ||
            normalized.Contains("sốt", StringComparison.Ordinal) || normalized.Contains("dị ứng", StringComparison.Ordinal) ||
            normalized.Contains("uống thuốc", StringComparison.Ordinal))
            refs.Add(new PolicyReference("POL-JOURNAL-01", "Sổ liên lạc và đơn nghỉ", "/so-lien-lac"));

        if (refs.Count == 0)
            refs.AddRange(KmsPolicyCatalog.AllGuideLinks);

        return refs;
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?<!\d)(?:\+84|0)?\d[\d\s.-]{7,13}\d(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex PhoneOrIdRegex();

    [GeneratedRegex(@"\b(?:HS\d{2,}|HP\d{6,}|CAM-REQ-[A-Z0-9-]+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RecordCodeRegex();

    // Matches explicit proper names after "bé"/"cháu" (e.g., "bé An", "bé Nguyễn Minh An") while allowing generic "đón bé".
    [GeneratedRegex(@"\b(?:bé|cháu)\s+[A-ZÀÁẢÃẠĂẮẰẲẴẶÂẤẦẨẪẬĐÈÉẺẼẸÊẾỀỂỄỆÌÍỈĨỊÒÓỎÕỌÔỐỒỔỖỘƠỚỜỞỠỢÙÚỦŨỤƯỨỪỬỮỰỲÝỶỸỴ][\p{L}]{1,}(?:\s+[A-ZÀÁẢÃẠĂẮẰẲẴẶÂẤẦẨẪẬĐÈÉẺẼẸÊẾỀỂỄỆÌÍỈĨỊÒÓỎÕỌÔỐỒỔỖỘƠỚỜỞỠỢÙÚỦŨỤƯỨỪỬỮỰỲÝỶỸỴ][\p{L}]+){0,3}", RegexOptions.CultureInvariant)]
    private static partial Regex ChildNameRegex();

    [GeneratedRegex(@"\blớp\s+(?:mầm|chồi|lá|nhà trẻ|[a-z]?\d+[a-z]?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ClassroomNameRegex();

    [GeneratedRegex(@"\b\d{1,5}(?:/\d{1,4})?\s+đường\b|\bđường\s+[\p{L}]+", RegexOptions.CultureInvariant)]
    private static partial Regex StreetAddressRegex();

    [GeneratedRegex(@"\b3[6-9](?:[.,]\d)?\s*độ\b|\b4[0-2](?:[.,]\d)?\s*độ\b", RegexOptions.CultureInvariant)]
    private static partial Regex BodyTempRegex();
}
