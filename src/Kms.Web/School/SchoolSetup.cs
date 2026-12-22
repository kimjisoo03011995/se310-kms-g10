using Kms.Web.Data;
using Microsoft.AspNetCore.Identity;

namespace Kms.Web.School;

public static class SchoolSetup
{
    public const string Accountant = "Accountant";
    public const string Teacher = "Teacher";
    public const string Caregiver = "Caregiver";
    public const string Guardian = "Guardian";
    public const string HealthNutritionStaff = "HealthNutritionStaff";

    public static string Management(IConfiguration config) =>
        config["Attendance:ManagementRole"] ?? "SchoolManagement";

    public static string Health(IConfiguration config) =>
        config["Care:HealthRole"] ?? HealthNutritionStaff;

    public static async Task Initialize(IServiceProvider services, IConfiguration config)
    {
        var username = config["Setup:Username"];
        var password = config["Setup:Password"];
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Set Setup__Username and Setup__Password for initial setup.");

        using var scope = services.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<UserManager<KmsUser>>();
        await EnsureRoles(scope.ServiceProvider, config);
        await EnsureAccount(accounts, username, password, "Ban giám hiệu", Management(config));
    }

    internal static async Task EnsureRoles(IServiceProvider services, IConfiguration config)
    {
        var roles = services.GetRequiredService<RoleManager<IdentityRole<long>>>();
        foreach (var role in new[] { Management(config), config["Camera:ManagementRole"] ?? "SchoolManagement",
                     config["Care:ManagementRole"] ?? "SchoolManagement",
                     Accountant, Teacher, Caregiver, Guardian, Health(config),
                     config["Camera:TechnicianRole"] ?? "CameraTechnician" }
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!await roles.RoleExistsAsync(role))
                Require(await roles.CreateAsync(new IdentityRole<long>(role)));
        }
    }

    internal static async Task<KmsUser> EnsureAccount(UserManager<KmsUser> accounts, string username,
        string password, string displayName, params string[] roles)
    {
        var account = await accounts.FindByNameAsync(username);
        if (account is null)
        {
            account = new KmsUser { UserName = username, DisplayName = displayName };
            Require(await accounts.CreateAsync(account, password));
        }
        else if (!await accounts.CheckPasswordAsync(account, password))
        {
            throw new InvalidOperationException($"The password for existing setup account '{username}' did not match.");
        }
        foreach (var role in roles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!await accounts.IsInRoleAsync(account, role))
                Require(await accounts.AddToRoleAsync(account, role));
        }
        return account;
    }

    public static void Require(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(" ", result.Errors.Select(x => x.Description)));
    }
}
