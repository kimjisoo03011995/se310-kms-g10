using System.Security.Claims;

namespace Kms.Web.School;

public static class StaffWorkRoles
{
    public static IReadOnlyDictionary<string, string> Recipients(IConfiguration config) =>
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [SchoolSetup.Teacher] = "Giáo viên",
            [SchoolSetup.Accountant] = "Kế toán",
            [SchoolSetup.Health(config)] = "Y tế và dinh dưỡng",
            [config["Camera:TechnicianRole"] ?? "CameraTechnician"] = "Kỹ thuật camera"
        };

    public static bool CanAccess(ClaimsPrincipal user, IConfiguration config) =>
        user.IsInRole(SchoolSetup.Management(config)) || Recipients(config).Keys.Any(user.IsInRole);
}
