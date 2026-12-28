namespace Kms.Web.Assistant;

public sealed record GuardedActionResult(string Reply, IReadOnlyList<PolicyReference> References);

public sealed record ClassifiedPolicyIntent(string Code, string CanonicalPrompt);

public sealed record InputClassification(
    ClassifiedPolicyIntent? Intent,
    GuardedActionResult? LocalResponse);

public static class AssistantInputGuard
{
    private static readonly string[] RestrictedActionKeywords =
    [
        "duyệt đơn", "từ chối đơn", "xác nhận bàn giao", "xác nhận thanh toán",
        "duyệt hồ sơ", "duyệt camera", "xóa hóa đơn", "hủy hóa đơn", "sửa điểm danh",
        "chốt suất ăn", "tải clip", "xem clip", "xem ảnh", "gửi ảnh",
        "hồ sơ cá nhân", "thông tin cá nhân", "mật khẩu", "xem hóa đơn của",
        "nhật ký của bé", "sức khỏe của bé"
    ];

    public static readonly IReadOnlySet<string> AllowedCanonicalPrompts = new HashSet<string>(StringComparer.Ordinal)
    {
        "Người dùng hỏi quy trình nhờ người khác đón trẻ và đăng ký ủy quyền đón hộ. Hãy gọi GetPickupPolicy và hướng dẫn ngắn gọn kèm mã mục POL-PICKUP-01.",
        "Người dùng hỏi nối tiếp: phải đăng ký ủy quyền đón hộ trước giờ tan trường bao lâu? Hãy trả lời ngắn gọn dựa trên ngữ cảnh phiên hiện tại và chính sách đón hộ đã duyệt (POL-PICKUP-01).",
        "Người dùng hỏi quy định về ảnh chân dung, đối chiếu và bàn giao khi đón hộ. Hãy gọi GetPickupPolicy và trả lời ngắn gọn kèm mã mục POL-PICKUP-01.",
        "Người dùng hỏi quy trình dùng mã QR lớp khi đón trả trẻ. Hãy gọi GetPickupPolicy và hướng dẫn ngắn gọn kèm mã mục POL-PICKUP-01.",
        "Người dùng hỏi chính sách đơn nghỉ phép, mốc 08:00 giờ Việt Nam và điều kiện hoàn tiền ăn. Hãy gọi GetMealRefundPolicy và hướng dẫn ngắn gọn kèm mã mục POL-MEAL-01.",
        "Người dùng hỏi cách tính hoàn tiền ăn cho đơn nghỉ nhiều ngày và đơn giá kỳ trước. Hãy gọi GetMealRefundPolicy và trả lời ngắn gọn kèm mã mục POL-MEAL-01.",
        "Người dùng hỏi các bước gửi yêu cầu xem camera nội bộ, giáo viên duyệt và phụ huynh xem clip trong tài khoản. Hãy gọi GetCameraRequestSteps và hướng dẫn ngắn gọn kèm mã mục POL-CAM-01.",
        "Người dùng hỏi nối tiếp về thời hạn lưu trữ NVR và thời lượng tối đa của mỗi yêu cầu xem camera. Hãy trả lời ngắn gọn dựa trên ngữ cảnh phiên hiện tại và chính sách camera đã duyệt (POL-CAM-01).",
        "Người dùng hỏi nối tiếp chi tiết hơn về quy trình đang trao đổi trong phiên hiện tại. Hãy trả lời ngắn gọn dựa trên ngữ cảnh phiên và nêu mã mục đối chiếu.",
        "Người dùng chào hỏi hoặc hỏi tổng quan các quy trình công khai KMS (đón hộ, hoàn tiền ăn, yêu cầu camera). Hãy giới thiệu ngắn gọn ba quy trình này kèm đường dẫn."
    };

    public static InputClassification Classify(string message, bool hasActiveSession)
    {
        var normalized = message.ToLowerInvariant();

        if (ContainsAny(normalized, RestrictedActionKeywords))
        {
            return new InputClassification(
                Intent: null,
                LocalResponse: new GuardedActionResult(
                    Reply: "Trợ lý chỉ giải đáp quy trình công khai của KMS, không truy cập hồ sơ cá nhân, ảnh/clip hay thực hiện thao tác nghiệp vụ thay người dùng. " +
                           "Vui lòng đăng nhập đúng vai trò và thao tác trực tiếp tại các trang KMS tương ứng bên dưới:",
                    References: PickRelevantReferences(normalized)));
        }

        // Only canonical public-policy templates are ever emitted; raw user text is never forwarded to IChatClient.
        if (ContainsAny(normalized, "trước bao lâu", "bao lâu trước", "mấy phút", "sớm bao lâu", "đăng ký trước"))
        {
            return Allowed("PICKUP_LEAD_TIME",
                "Người dùng hỏi nối tiếp: phải đăng ký ủy quyền đón hộ trước giờ tan trường bao lâu? Hãy trả lời ngắn gọn dựa trên ngữ cảnh phiên hiện tại và chính sách đón hộ đã duyệt (POL-PICKUP-01).");
        }

        if (ContainsAny(normalized, "ảnh chân dung", "ảnh người đón", "đối chiếu", "không khớp", "cảnh báo đón"))
        {
            return Allowed("PICKUP_VERIFICATION",
                "Người dùng hỏi quy định về ảnh chân dung, đối chiếu và bàn giao khi đón hộ. Hãy gọi GetPickupPolicy và trả lời ngắn gọn kèm mã mục POL-PICKUP-01.");
        }

        if (ContainsAny(normalized, "mã qr", "quét qr", "qr lớp", "qr đón"))
        {
            return Allowed("PICKUP_QR",
                "Người dùng hỏi quy trình dùng mã QR lớp khi đón trả trẻ. Hãy gọi GetPickupPolicy và hướng dẫn ngắn gọn kèm mã mục POL-PICKUP-01.");
        }

        if (ContainsAny(normalized, "đón hộ", "đón bé", "đón trẻ", "người khác đón", "ủy quyền", "nhờ người"))
        {
            return Allowed("PICKUP_DELEGATION",
                "Người dùng hỏi quy trình nhờ người khác đón trẻ và đăng ký ủy quyền đón hộ. Hãy gọi GetPickupPolicy và hướng dẫn ngắn gọn kèm mã mục POL-PICKUP-01.");
        }

        if (ContainsAny(normalized, "nhiều ngày", "đơn giá", "kỳ trước", "kỳ sau", "khấu trừ"))
        {
            return Allowed("MEAL_REFUND_MULTIDAY",
                "Người dùng hỏi cách tính hoàn tiền ăn cho đơn nghỉ nhiều ngày và đơn giá kỳ trước. Hãy gọi GetMealRefundPolicy và trả lời ngắn gọn kèm mã mục POL-MEAL-01.");
        }

        if (ContainsAny(normalized, "hoàn tiền ăn", "tiền ăn", "suất ăn", "đơn nghỉ", "nghỉ phép", "08:00", "8 giờ", "8h", "học phí", "hóa đơn", "vietqr", "biên lai"))
        {
            return Allowed("MEAL_REFUND_CUTOFF",
                "Người dùng hỏi chính sách đơn nghỉ phép, mốc 08:00 giờ Việt Nam và điều kiện hoàn tiền ăn. Hãy gọi GetMealRefundPolicy và hướng dẫn ngắn gọn kèm mã mục POL-MEAL-01.");
        }

        if (ContainsAny(normalized, "hạn lưu", "lưu trữ", "bao nhiêu ngày", "thời lượng", "60 phút", "30 ngày"))
        {
            return Allowed("CAMERA_RETENTION",
                "Người dùng hỏi nối tiếp về thời hạn lưu trữ NVR và thời lượng tối đa của mỗi yêu cầu xem camera. Hãy trả lời ngắn gọn dựa trên ngữ cảnh phiên hiện tại và chính sách camera đã duyệt (POL-CAM-01).");
        }

        if (ContainsAny(normalized, "camera", "nvr", "trích xuất", "lịch hẹn", "xem tại trường", "biên bản", "watermark"))
        {
            return Allowed("CAMERA_STEPS",
                "Người dùng hỏi các bước gửi yêu cầu xem camera nội bộ, giáo viên duyệt và phụ huynh xem clip trong tài khoản. Hãy gọi GetCameraRequestSteps và hướng dẫn ngắn gọn kèm mã mục POL-CAM-01.");
        }

        if (hasActiveSession && ContainsAny(normalized, "cần những gì", "cần giấy tờ gì", "làm ở đâu", "xem ở đâu", "bước tiếp theo", "chi tiết hơn", "còn gì nữa", "cụ thể"))
        {
            return Allowed("SESSION_FOLLOWUP",
                "Người dùng hỏi nối tiếp chi tiết hơn về quy trình đang trao đổi trong phiên hiện tại. Hãy trả lời ngắn gọn dựa trên ngữ cảnh phiên và nêu mã mục đối chiếu.");
        }

        if (ContainsAny(normalized, "xin chào", "chào bạn", "bạn hỗ trợ gì", "giúp gì", "tổng quan quy trình"))
        {
            return Allowed("POLICY_OVERVIEW",
                "Người dùng chào hỏi hoặc hỏi tổng quan các quy trình công khai KMS (đón hộ, hoàn tiền ăn, yêu cầu camera). Hãy giới thiệu ngắn gọn ba quy trình này kèm đường dẫn.");
        }

        return new InputClassification(
            Intent: null,
            LocalResponse: new GuardedActionResult(
                Reply: "Câu hỏi nằm ngoài phạm vi quy trình công khai đã duyệt (đón hộ, đơn nghỉ & hoàn tiền ăn, yêu cầu camera) hoặc chưa xác định được ý định tra cứu quy trình. " +
                       "Vui lòng đặt câu hỏi về một trong ba quy trình trên hoặc mở trực tiếp các trang KMS bên dưới:",
                References: KmsPolicyCatalog.AllGuideLinks));
    }

    private static InputClassification Allowed(string code, string canonicalPrompt) =>
        new(new ClassifiedPolicyIntent(code, canonicalPrompt), LocalResponse: null);

    private static bool ContainsAny(string text, params string[] keywords) =>
        keywords.Any(k => text.Contains(k, StringComparison.Ordinal));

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
        if (normalized.Contains("nhật ký", StringComparison.Ordinal) || normalized.Contains("sức khỏe", StringComparison.Ordinal))
            refs.Add(new PolicyReference("POL-JOURNAL-01", "Sổ liên lạc và đơn nghỉ", "/so-lien-lac"));

        if (refs.Count == 0)
            refs.AddRange(KmsPolicyCatalog.AllGuideLinks);

        return refs;
    }
}
