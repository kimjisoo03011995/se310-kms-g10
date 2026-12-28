namespace Kms.Web.Assistant;

public sealed record PolicyReference(string Code, string Title, string Url);

public sealed record PolicyDocument(string Code, string Title, string Url, string Summary);

public static class KmsPolicyCatalog
{
    public static readonly PolicyDocument Pickup = new(
        Code: "POL-PICKUP-01",
        Title: "Quy trình đón trẻ và ủy quyền đón hộ",
        Url: "/attend",
        Summary: """
            - Đón trả trẻ thực hiện qua mã QR của lớp trong phiên còn hiệu lực.
            - Phụ huynh nhờ người khác đón hộ phải tạo ủy quyền trước giờ tan trường ít nhất 30 phút.
            - Hồ sơ ủy quyền bắt buộc có ảnh chân dung rõ mặt, họ tên, số điện thoại và khung giờ có hiệu lực.
            - Người đón hộ mang giấy tờ gốc đến cổng. Giáo viên đối chiếu khuôn mặt, họ tên và nhập bốn số cuối trên giấy tờ trước khi bàn giao. Người đón hộ không cần tài khoản.
            - Phụ huynh thao tác đăng ký đón hộ và theo dõi tại trang Điểm danh và đón trẻ (/attend).
            """);

    public static readonly PolicyDocument MealRefund = new(
        Code: "POL-MEAL-01",
        Title: "Chính sách đơn nghỉ và hoàn tiền ăn",
        Url: "/hoc-phi",
        Summary: """
            - Thời điểm gửi đơn nghỉ tính theo giờ Việt Nam (UTC+7).
            - Trước 08:00 nghĩa là gửi lúc < 08:00; gửi đúng 08:00 hoặc sau 08:00 không đủ điều kiện hoàn tiền ăn cho ngày đó.
            - Với đơn nhiều ngày, hệ thống xét riêng từng ngày và bản chốt suất ăn (meal roster) của lớp.
            - Chỉ các suất ăn đã chốt và đủ điều kiện mới được khấu trừ sang hóa đơn kỳ kế tiếp theo đơn giá tiền ăn của kỳ trước; mỗi suất chỉ hoàn tối đa một lần.
            - Phụ huynh gửi đơn nghỉ tại /attend, theo dõi giải trình tại /so-lien-lac và xem bảng kê hóa đơn tại /hoc-phi.
            """);

    public static readonly PolicyDocument Camera = new(
        Code: "POL-CAM-01",
        Title: "Quy trình yêu cầu xem camera nội bộ",
        Url: "/camera",
        Summary: """
            - Thời hạn lưu trữ NVR mặc định trong hệ thống demo là 30 ngày; mỗi yêu cầu trích xuất tối đa 60 phút.
            - Phụ huynh có thể gửi yêu cầu tại /camera bất cứ lúc nào, chọn khung giờ đã qua còn trong hạn lưu. Ghi chú là tùy chọn.
            - Giáo viên đang phụ trách lớp duyệt hoặc từ chối có lý do. Yêu cầu được duyệt sẽ chuyển sang trích xuất clip có watermark.
            - Khi clip sẵn sàng, phụ huynh đã gửi yêu cầu nhận thông báo trong KMS và xem clip tại chi tiết yêu cầu.
            """);

    public static readonly IReadOnlyList<PolicyReference> AllGuideLinks =
    [
        new(Pickup.Code, Pickup.Title, Pickup.Url),
        new(MealRefund.Code, MealRefund.Title, MealRefund.Url),
        new("POL-JOURNAL-01", "Sổ liên lạc và đơn nghỉ", "/so-lien-lac"),
        new(Camera.Code, Camera.Title, Camera.Url)
    ];

    public static PolicyReference ToReference(PolicyDocument doc) => new(doc.Code, doc.Title, doc.Url);
}
