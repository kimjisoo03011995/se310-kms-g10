using System.ComponentModel.DataAnnotations;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Kms.Web.Pages.Account;

[AllowAnonymous]
public sealed class RegisterModel(UserManager<KmsUser> accounts, RoleManager<IdentityRole<long>> roles,
    SignInManager<KmsUser> signIn, KmsDbContext db) : PageModel
{
    [BindProperty, Required, StringLength(150)] public string FullName { get; set; } = "";
    [BindProperty, Required, StringLength(64)] public string Username { get; set; } = "";
    [BindProperty, Required, StringLength(128, MinimumLength = 8)] public string Password { get; set; } = "";

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        if (!await roles.RoleExistsAsync(SchoolSetup.Guardian))
        {
            ModelState.AddModelError("", "Nhà trường chưa mở đăng ký tài khoản.");
            return Page();
        }
        await using var transaction = await db.Database.BeginTransactionAsync(HttpContext.RequestAborted);
        var user = new KmsUser { UserName = Username.Trim(), DisplayName = FullName.Trim() };
        var result = await accounts.CreateAsync(user, Password);
        if (result.Succeeded) result = await accounts.AddToRoleAsync(user, SchoolSetup.Guardian);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) ModelState.AddModelError("", error.Description);
            return Page();
        }
        await transaction.CommitAsync(HttpContext.RequestAborted);
        await signIn.SignInAsync(user, false);
        return RedirectToPage("/Enrollment");
    }
}
