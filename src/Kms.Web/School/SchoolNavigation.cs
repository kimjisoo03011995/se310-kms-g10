using System.Globalization;
using System.Security.Claims;

namespace Kms.Web.School;

public record SchoolModule(string Path, string Label, string Title, string Icon, string Description, bool IsDaily = false);

public sealed record SchoolModuleGroup(string Title, IReadOnlyList<SchoolModule> Items);

public static class SchoolNavigation
{
    private static readonly SchoolModule[] Modules =
    [
        new("/tuyen-sinh", "Tuyển sinh", "Tuyển sinh", "user-round-plus", "Theo dõi hồ sơ và kết quả xếp lớp"),
        new("/attend", "Điểm danh", "Điểm danh và đón trẻ", "scan-line", "Điểm danh, quét QR và đón hộ", IsDaily: true),
        new("/so-lien-lac", "Sổ liên lạc", "Sổ liên lạc", "messages-square", "Nhật ký, tin nhắn và thông báo", IsDaily: true),
        new("/suc-khoe", "Sức khỏe", "Sức khỏe và tăng trưởng", "heart-pulse", "Hồ sơ sức khỏe và biểu đồ WHO", IsDaily: true),
        new("/thuc-don", "Thực đơn", "Dinh dưỡng và thực đơn", "soup", "Thực đơn tuần, kho và cảnh báo dị ứng", IsDaily: true),
        new("/hoc-phi", "Học phí", "Học phí", "wallet", "Hóa đơn, thanh toán và biên lai"),
        new("/camera", "Camera", "Yêu cầu camera", "cctv", "Gửi yêu cầu và theo dõi lịch hẹn"),
        new("/bao-cao", "Báo cáo", "Báo cáo quản trị", "chart-column", "Theo dõi số liệu, xuất Excel và PDF"),
        new("/tro-ly", "Trợ lý", "Trợ lý quy trình", "bot", "Tra cứu quy định của nhà trường")
    ];

    private static readonly string[] DailyOrder = ["/attend", "/so-lien-lac", "/thuc-don", "/suc-khoe"];

    public static IEnumerable<SchoolModule> Visible(bool canReport) =>
        Modules.Where(item => canReport || item.Path != "/bao-cao");

    public static IEnumerable<SchoolModule> Visible(ClaimsPrincipal user, IConfiguration config)
    {
        if (user.Identity?.IsAuthenticated != true) return [];

        var isManagement = user.IsInRole(SchoolSetup.Management(config));
        var isTeacher = user.IsInRole(SchoolSetup.Teacher);
        var isCaregiver = user.IsInRole(SchoolSetup.Caregiver);
        var isGuardian = user.IsInRole(SchoolSetup.Guardian);
        var isAccountant = user.IsInRole(SchoolSetup.Accountant);
        var isHealth = user.IsInRole(SchoolSetup.Health(config));
        var isCameraTech = user.IsInRole(config["Camera:TechnicianRole"] ?? "CameraTechnician");
        var canReport = ReportService.CanAccess(user, config);
        var hasKnownRole = isManagement || isTeacher || isCaregiver || isGuardian || isAccountant || isHealth || isCameraTech;

        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/tro-ly" };
        if (isManagement)
            allowed.UnionWith(["/tuyen-sinh", "/attend", "/so-lien-lac", "/suc-khoe", "/thuc-don", "/camera", "/bao-cao"]);
        if (isTeacher || isCaregiver)
            allowed.UnionWith(["/attend", "/so-lien-lac", "/suc-khoe", "/thuc-don", "/camera"]);
        if (isGuardian)
            allowed.UnionWith(["/tuyen-sinh", "/attend", "/so-lien-lac", "/suc-khoe", "/thuc-don", "/hoc-phi", "/camera"]);
        if (isAccountant)
            allowed.UnionWith(["/hoc-phi", "/bao-cao"]);
        if (isHealth)
            allowed.UnionWith(["/suc-khoe", "/thuc-don"]);
        if (isCameraTech)
            allowed.Add("/camera");
        if (canReport)
            allowed.Add("/bao-cao");
        if (!hasKnownRole)
            allowed.Add("/attend");

        return Modules
            .Where(item => allowed.Contains(item.Path))
            .Select(item => AdaptForUser(item, isManagement, isTeacher || isCaregiver, isGuardian, isHealth, isCameraTech, !hasKnownRole));
    }

    private static SchoolModule AdaptForUser(
        SchoolModule item,
        bool isManagement,
        bool isClassStaff,
        bool isGuardian,
        bool isHealth,
        bool isCameraTech,
        bool isDelegated) => item.Path switch
        {
            "/camera" when isCameraTech && !isManagement =>
                item with { Title = "Quản lý camera NVR", Description = "Quản lý thiết bị NVR và xử lý yêu cầu trích xuất" },
            "/camera" when isManagement =>
                item with { Title = "Quản lý camera", Description = "Thẩm định yêu cầu trích xuất và quản lý thiết bị NVR" },
            "/tuyen-sinh" when isManagement =>
                item with { Description = "Quản lý lớp học, nhân sự và phê duyệt hồ sơ nhập học" },
            "/thuc-don" when isGuardian && !isHealth && !isManagement =>
                item with { Description = "Xem thực đơn tuần và cảnh báo dị ứng của bé" },
            "/thuc-don" when isClassStaff && !isHealth && !isManagement =>
                item with { Description = "Xem thực đơn tuần và cảnh báo dị ứng của lớp" },
            "/attend" when isDelegated =>
                item with { Description = "Quét mã QR và gửi yêu cầu đón trẻ được ủy quyền" },
            "/attend" when isGuardian && !isClassStaff =>
                item with { Description = "Quét mã QR đón trẻ, đăng ký đón hộ và gửi đơn nghỉ" },
            _ => item
        };

    public static IReadOnlyList<SchoolModuleGroup> Grouped(bool canReport)
    {
        var visible = Visible(canReport).ToList();
        return GroupList(visible, "Phân hệ làm việc");
    }

    public static IReadOnlyList<SchoolModuleGroup> Grouped(ClaimsPrincipal user, IConfiguration config)
    {
        var visible = Visible(user, config).ToList();
        var isDelegated = IsDelegatedPickupOnly(user, config);
        return GroupList(visible, isDelegated ? "Tiện ích đón trẻ" : "Phân hệ làm việc");
    }

    private static IReadOnlyList<SchoolModuleGroup> GroupList(List<SchoolModule> visible, string singleGroupTitle)
    {
        var daily = DailyOrder
            .Select(path => visible.FirstOrDefault(item => item.Path == path))
            .Where(item => item is not null)
            .Cast<SchoolModule>()
            .ToList();
        var management = visible.Where(item => !item.IsDaily).ToList();

        if (visible.Count <= 4)
        {
            var combined = daily.Concat(management).ToList();
            return combined.Count == 0 ? [] : [new SchoolModuleGroup(singleGroupTitle, combined)];
        }

        var groups = new List<SchoolModuleGroup>();
        if (daily.Count > 0) groups.Add(new SchoolModuleGroup("Hoạt động hằng ngày", daily));
        if (management.Count > 0) groups.Add(new SchoolModuleGroup("Quản lý & tiện ích", management));
        return groups;
    }

    public static bool IsDelegatedPickupOnly(ClaimsPrincipal user, IConfiguration config)
    {
        if (user.Identity?.IsAuthenticated != true) return false;
        return !user.IsInRole(SchoolSetup.Management(config))
            && !user.IsInRole(SchoolSetup.Teacher)
            && !user.IsInRole(SchoolSetup.Caregiver)
            && !user.IsInRole(SchoolSetup.Guardian)
            && !user.IsInRole(SchoolSetup.Accountant)
            && !user.IsInRole(SchoolSetup.Health(config))
            && !user.IsInRole(config["Camera:TechnicianRole"] ?? "CameraTechnician");
    }

    public static string? PrimaryRoleLabel(ClaimsPrincipal user, IConfiguration config)
    {
        if (user.Identity?.IsAuthenticated != true) return null;
        if (user.IsInRole(SchoolSetup.Management(config))) return "Ban giám hiệu";
        if (user.IsInRole(SchoolSetup.Teacher)) return "Giáo viên";
        if (user.IsInRole(SchoolSetup.Caregiver)) return "Bảo mẫu";
        if (user.IsInRole(SchoolSetup.Guardian)) return "Phụ huynh";
        if (user.IsInRole(SchoolSetup.Accountant)) return "Kế toán";
        if (user.IsInRole(SchoolSetup.Health(config))) return "Y tế & dinh dưỡng";
        if (user.IsInRole(config["Camera:TechnicianRole"] ?? "CameraTechnician")) return "Kỹ thuật camera";
        return "Người đón hộ";
    }

    public static string HeroSubtitle(ClaimsPrincipal user, IConfiguration config)
    {
        if (IsDelegatedPickupOnly(user, config))
            return "Theo dõi ủy quyền đón trẻ và quy trình bàn giao an toàn";
        if (user.IsInRole(SchoolSetup.Guardian)
            && !user.IsInRole(SchoolSetup.Management(config))
            && !user.IsInRole(SchoolSetup.Teacher)
            && !user.IsInRole(SchoolSetup.Caregiver)
            && !user.IsInRole(SchoolSetup.Accountant)
            && !user.IsInRole(SchoolSetup.Health(config))
            && !user.IsInRole(config["Camera:TechnicianRole"] ?? "CameraTechnician"))
            return "Theo dõi lịch học, sức khỏe, thực đơn và liên lạc cùng nhà trường";
        return "Chọn phân hệ bên dưới để bắt đầu công việc hôm nay";
    }

    public static string AvatarInitial(string? displayName, string? username)
    {
        var source = !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim() : username?.Trim();
        if (string.IsNullOrEmpty(source)) return "K";
        return char.ToUpper(source[0], new CultureInfo("vi-VN")).ToString();
    }

    public static string FormatFullDate(DateOnly date)
    {
        var vi = new CultureInfo("vi-VN");
        var raw = date.ToString("dddd, d 'tháng' M, yyyy", vi);
        return raw.Length > 0 ? char.ToUpper(raw[0], vi) + raw[1..] : raw;
    }

    public static string FormatToday() =>
        FormatFullDate(DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime));
}
