using Kms.Web.Data;
using Microsoft.AspNetCore.Identity;

namespace Kms.Web.School;

public static class SchoolSetup
{
    public const string Accountant = "Accountant";
    public const string Teacher = "Teacher";
    public const string Caregiver = "Caregiver";
    public const string Guardian = "Guardian";

    public static string Management(IConfiguration config) =>
        config["Attendance:ManagementRole"] ?? "SchoolManagement";

    public static async Task Initialize(IServiceProvider services, IConfiguration config)
    {
        var username = config["Setup:Username"];
        var password = config["Setup:Password"];
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Set Setup__Username and Setup__Password for initial setup.");

        using var scope = services.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<long>>>();
        var accounts = scope.ServiceProvider.GetRequiredService<UserManager<KmsUser>>();
        var management = Management(config);
        foreach (var role in new[] { management, Accountant, Teacher, Caregiver, Guardian,
                     config["Camera:TechnicianRole"] ?? "CameraTechnician" }.Distinct())
        {
            if (!await roles.RoleExistsAsync(role))
                Require(await roles.CreateAsync(new IdentityRole<long>(role)));
        }
        var account = await accounts.FindByNameAsync(username);
        if (account is null)
        {
            account = new KmsUser { UserName = username, DisplayName = "Ban giám hiệu" };
            Require(await accounts.CreateAsync(account, password));
        }
        else if (!await accounts.CheckPasswordAsync(account, password))
        {
            throw new InvalidOperationException("The existing account password did not match.");
        }
        if (!await accounts.IsInRoleAsync(account, management))
            Require(await accounts.AddToRoleAsync(account, management));
    }

    public static void Require(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(" ", result.Errors.Select(x => x.Description)));
    }
}
