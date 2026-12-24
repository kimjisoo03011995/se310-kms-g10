namespace Kms.Web.School;

public record SchoolModule(string Path, string Label, string Title, string Icon, string Description);

public static class SchoolNavigation
{
    private static readonly SchoolModule[] Modules =
    [
        new("/tuyen-sinh", "Tuyển sinh", "Tuyển sinh", "user-round-plus", "Gửi và theo dõi hồ sơ nhập học."),
        new("/attend", "Điểm danh", "Điểm danh và đón trẻ", "scan-line", "Điểm danh, quét QR và đăng ký đón hộ."),
        new("/so-lien-lac", "Sổ liên lạc", "Sổ liên lạc", "messages-square", "Nhật ký, tin nhắn và thông báo."),
        new("/suc-khoe", "Sức khỏe", "Sức khỏe và tăng trưởng", "heart-pulse", "Hồ sơ sức khỏe và biểu đồ WHO."),
        new("/thuc-don", "Thực đơn", "Dinh dưỡng và thực đơn", "soup", "Thực đơn tuần, kho và cảnh báo dị ứng."),
        new("/hoc-phi", "Học phí", "Học phí", "wallet", "Hóa đơn, thanh toán và biên lai."),
        new("/camera", "Camera", "Yêu cầu camera", "cctv", "Gửi yêu cầu và theo dõi lịch hẹn."),
        new("/bao-cao", "Báo cáo", "Báo cáo quản trị", "chart-column", "Theo dõi số liệu, xuất Excel và PDF."),
        new("/tro-ly", "Trợ lý", "Trợ lý quy trình", "bot", "Tra cứu quy định của nhà trường.")
    ];

    public static IEnumerable<SchoolModule> Visible(bool canReport) =>
        Modules.Where(item => canReport || item.Path != "/bao-cao");
}
