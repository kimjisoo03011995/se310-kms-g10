using System.Globalization;
using System.Security.Claims;
using Kms.Web.Attendance;
using Kms.Web.Camera;
using Kms.Web.Care;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.School;

public record SchoolModule(string Path, string Label, string Title, string Icon, string Description, bool IsDaily = false);

public sealed record SchoolModuleGroup(string Title, IReadOnlyList<SchoolModule> Items);

public sealed class SchoolNavigation(
    KmsDbContext db, AttendanceScope attendance, CareScope care, CameraScope camera, IConfiguration config)
{
    private static readonly SchoolModule[] Modules =
    [
        new("/tuyen-sinh", "Tuyển sinh", "Tuyển sinh", "user-round-plus", "Theo dõi hồ sơ và kết quả xếp lớp"),
        new("/attend", "Điểm danh", "Điểm danh và đón trẻ", "scan-line", "Điểm danh, quét QR và đón hộ", IsDaily: true),
        new("/so-lien-lac", "Sổ liên lạc", "Sổ liên lạc", "messages-square", "Nhật ký, tin nhắn và thông báo", IsDaily: true),
        new("/thong-bao", "Thông báo", "Thông báo", "messages-square", "Xem thông báo do hệ thống gửi"),
        new("/cong-viec", "Công việc", "Công việc nội bộ", "messages-square", "Giao việc và nhận tin nhắn nội bộ"),
        new("/suc-khoe", "Sức khỏe", "Sức khỏe và tăng trưởng", "heart-pulse", "Hồ sơ sức khỏe và biểu đồ WHO", IsDaily: true),
        new("/thuc-don", "Thực đơn", "Dinh dưỡng và thực đơn", "soup", "Thực đơn tuần, kho và cảnh báo dị ứng", IsDaily: true),
        new("/hoc-phi", "Học phí", "Học phí", "wallet", "Hóa đơn, thanh toán và biên lai"),
        new("/camera", "Camera", "Yêu cầu camera", "cctv", "Gửi yêu cầu và theo dõi lịch hẹn"),
        new("/bao-cao", "Báo cáo", "Báo cáo quản trị", "chart-column", "Theo dõi số liệu, xuất Excel và PDF"),
        new("/tro-ly", "Trợ lý", "Trợ lý quy trình", "bot", "Tra cứu quy định của nhà trường")
    ];

    private static readonly string[] DailyOrder = ["/attend", "/so-lien-lac", "/thuc-don", "/suc-khoe"];

    private Task<IReadOnlyList<SchoolModule>>? visibleModules;
    private Task<Dictionary<string, int>>? unreadCounts;

    public bool ShowsCameraBadge(ClaimsPrincipal user) => user.IsInRole(SchoolSetup.Teacher) &&
        !user.IsInRole(camera.ManagementRole) && !user.IsInRole(camera.TechnicianRole);

    public bool ShowsNoticeCountOnlyInModule(ClaimsPrincipal user, string path) => path switch
    {
        "/hoc-phi" => user.IsInRole(SchoolSetup.Accountant),
        "/suc-khoe" => user.IsInRole(care.HealthRole),
        _ => false
    };

    public Task<Dictionary<string, int>> UnreadAsync(ClaimsPrincipal user, CancellationToken ct) =>
        unreadCounts ??= LoadUnreadAsync(user, ct);

    private async Task<Dictionary<string, int>> LoadUnreadAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return new();
        var rows = await db.Notifications.AsNoTracking().Where(n => n.RecipientId == actor && n.ReadAtUtc == null)
            .GroupBy(n => n.RelativeUrl).Select(g => new { Url = g.Key, Count = g.Count() }).ToListAsync(ct);
        var counts = rows.Where(x => x.Url?.StartsWith('/') == true)
            .GroupBy(x => x.Url!.Split('?', '#')[0])
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Count), StringComparer.OrdinalIgnoreCase);
        counts["/thong-bao"] = rows.Sum(x => x.Count);
        if (user.IsInRole(SchoolSetup.Management(config)))
            counts["/tuyen-sinh"] = counts.GetValueOrDefault("/tuyen-sinh") +
                await db.EnrollmentApplications.CountAsync(a => a.Status == AdmissionStatus.Submitted, ct);
        if (ShowsCameraBadge(user) && (await VisibleAsync(user, ct)).Any(item => item.Path == "/camera"))
        {
            var assignedToClass = await camera.Assignments(actor, camera.Today).AnyAsync(ct);
            var hiddenIds = await camera.HiddenRequests(actor, assignedToClass).Select(x => x.Id).ToListAsync(ct);
            var hiddenLinks = hiddenIds.Select(id => $"/camera?request={id}").ToList();
            var unreadLinks = await camera.Notices(actor, hiddenLinks).Where(n => n.ReadAtUtc == null)
                .Select(n => n.RelativeUrl).ToListAsync(ct);
            var pendingIds = assignedToClass ? await camera.PendingReviewIds(actor, ct) : [];
            counts["/camera"] = CameraScope.AttentionCount(pendingIds, unreadLinks);
        }
        return counts;
    }

    public Task<IReadOnlyList<SchoolModule>> VisibleAsync(ClaimsPrincipal user, CancellationToken ct) =>
        visibleModules ??= LoadVisibleAsync(user, ct);

    private async Task<IReadOnlyList<SchoolModule>> LoadVisibleAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.Identity?.IsAuthenticated != true ||
            !long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return [];

        var isManagement = user.IsInRole(SchoolSetup.Management(config));
        var isAccountant = user.IsInRole(SchoolSetup.Accountant);
        var isHealth = user.IsInRole(care.HealthRole);
        var managesCare = user.IsInRole(care.ManagementRole);
        var managesCamera = user.IsInRole(camera.ManagementRole);
        var isCameraTech = user.IsInRole(camera.TechnicianRole);
        var now = attendance.UtcNow;
        var rooms = attendance.Assignments(actor, attendance.Today).Select(x => x.ClassroomId);
        var placements = attendance.Placements(attendance.Today);
        var children = db.GuardianStudents.Where(x => x.GuardianUserId == actor).Select(x => x.StudentId);
        var access = await db.Users.AsNoTracking().Where(x => x.Id == actor)
            .Select(x => new
            {
                AssignedToClass = rooms.Any(),
                HasChild = children.Any(),
                HasActiveChildPlacement = placements.Any(p => children.Contains(p.StudentId)),
                HasEnrollment = db.EnrollmentApplications.Any(a => a.GuardianUserId == x.Id),
                HasDelegation = db.PickupDelegations.Any(d => d.DelegateUserId == x.Id && d.RevokedAtUtc == null &&
                    d.ValidFromUtc <= now && d.ValidUntilUtc > now),
                HasNotices = db.Notifications.Any(n => n.RecipientId == x.Id)
            })
            .SingleOrDefaultAsync(ct);
        if (access is null) return [];

        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (user.IsInRole(SchoolSetup.Guardian))
            allowed.Add("/tro-ly");
        var hasClassOrChild = access.AssignedToClass || access.HasChild;
        if (isManagement || access.HasEnrollment)
            allowed.Add("/tuyen-sinh");
        if (hasClassOrChild || access.HasDelegation)
            allowed.Add("/attend");
        if (hasClassOrChild)
            allowed.Add("/so-lien-lac");
        else if (access.HasNotices && !isManagement && !isAccountant && !isHealth && !isCameraTech)
            allowed.Add("/thong-bao");
        if (hasClassOrChild || isHealth || managesCare)
            allowed.UnionWith(["/suc-khoe", "/thuc-don"]);
        if (isAccountant || access.HasChild)
            allowed.Add("/hoc-phi");
        if (managesCamera || isCameraTech || access.AssignedToClass || access.HasActiveChildPlacement)
            allowed.Add("/camera");
        if (ReportService.CanAccess(user, config))
            allowed.Add("/bao-cao");
        if (StaffWorkRoles.CanAccess(user, config))
            allowed.Add("/cong-viec");

        return Modules
            .Where(item => allowed.Contains(item.Path))
            .Select(item => AdaptForUser(item, isManagement, managesCare, managesCamera,
                access.AssignedToClass, access.HasChild, isHealth, isCameraTech, !hasClassOrChild && access.HasDelegation))
            .ToArray();
    }

    private static SchoolModule AdaptForUser(
        SchoolModule item,
        bool isManagement,
        bool managesCare,
        bool managesCamera,
        bool isClassStaff,
        bool isGuardian,
        bool isHealth,
        bool isCameraTech,
        bool isDelegated) => item.Path switch
        {
            "/camera" when isCameraTech && !managesCamera =>
                item with { Title = "Quản lý camera NVR", Description = "Quản lý thiết bị NVR và xử lý yêu cầu trích xuất" },
            "/camera" when managesCamera =>
                item with { Title = "Quản lý camera", Description = "Theo dõi yêu cầu trích xuất và quản lý thiết bị NVR" },
            "/tuyen-sinh" when isManagement =>
                item with { Description = "Quản lý lớp học, nhân sự và phê duyệt hồ sơ nhập học" },
            "/thuc-don" when isGuardian && !isHealth && !managesCare =>
                item with { Description = "Xem thực đơn tuần và cảnh báo dị ứng của bé" },
            "/thuc-don" when isClassStaff && !isHealth && !managesCare =>
                item with { Description = "Xem thực đơn tuần và cảnh báo dị ứng của lớp" },
            "/attend" when isDelegated =>
                item with { Description = "Quét mã QR và gửi yêu cầu đón trẻ được ủy quyền" },
            "/attend" when isGuardian && !isClassStaff =>
                item with { Description = "Quét mã QR đón trẻ, đăng ký đón hộ và gửi đơn nghỉ" },
            _ => item
        };

    public async Task<IReadOnlyList<SchoolModuleGroup>> GroupedAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var visible = await VisibleAsync(user, ct);
        var isDelegated = IsDelegatedPickupOnly(user, config);
        return GroupList(visible, isDelegated ? "Tiện ích đón trẻ" : "Phân hệ làm việc");
    }

    private static IReadOnlyList<SchoolModuleGroup> GroupList(IReadOnlyList<SchoolModule> visible, string singleGroupTitle)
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
