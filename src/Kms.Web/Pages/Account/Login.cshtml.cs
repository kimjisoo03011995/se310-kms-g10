using System.ComponentModel.DataAnnotations;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Kms.Web.Pages.Account;

[AllowAnonymous]
public sealed class LoginModel(SignInManager<KmsUser> signIn) : PageModel
{
    [BindProperty, Required, StringLength(256)] public string Username { get; set; } = "";
    [BindProperty, Required, StringLength(128)] public string Password { get; set; } = "";
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public async Task<IActionResult> OnPostAsync()
    {
        if (ModelState.IsValid && await signIn.UserManager.FindByNameAsync(Username.Trim()) is { } user)
        {
            var roles = await signIn.UserManager.GetRolesAsync(user);
            if (roles.Any(role => !string.Equals(role, SchoolSetup.Caregiver, StringComparison.OrdinalIgnoreCase)) &&
                (await signIn.PasswordSignInAsync(user, Password, false, true)).Succeeded)
                return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/");
        }
        ModelState.AddModelError("", "Tài khoản hoặc mật khẩu chưa đúng, hoặc tài khoản tạm khóa.");
        return Page();
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        await signIn.SignOutAsync();
        return RedirectToPage("/Index");
    }
}
