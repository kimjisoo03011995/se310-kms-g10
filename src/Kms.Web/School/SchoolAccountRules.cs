using Kms.Web.Data;
using Microsoft.AspNetCore.Identity;

namespace Kms.Web.School;

public sealed class SchoolAccountRules : IUserValidator<KmsUser>, IPasswordValidator<KmsUser>
{
    public const int UsernameMinLength = 3;
    public const int UsernameMaxLength = 64;
    public const int PasswordMinLength = 8;
    public const int PasswordMaxLength = 128;
    public const string UsernameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-";
    public const string UsernamePattern = @"[A-Za-z0-9._\-]+";
    public const string UsernameHint = "Từ 3 đến 64 ký tự. Dùng chữ không dấu, số, dấu chấm, gạch dưới hoặc gạch nối.";
    public const string PasswordHint = "Từ 8 đến 128 ký tự. Có chữ hoa, chữ thường, số và ít nhất một ký tự ngoài chữ và số. Dùng ký tự bàn phím ASCII, không dùng dấu tiếng Việt, emoji, tab hoặc xuống dòng.";

    public Task<IdentityResult> ValidateAsync(UserManager<KmsUser> manager, KmsUser user)
    {
        var length = user.UserName?.Length ?? 0;
        return Task.FromResult(length is >= UsernameMinLength and <= UsernameMaxLength
            ? IdentityResult.Success
            : IdentityResult.Failed(new IdentityError { Code = "UsernameLength", Description = UsernameHint }));
    }

    public Task<IdentityResult> ValidateAsync(UserManager<KmsUser> manager, KmsUser user, string? password)
    {
        if (password is null || password.Length > PasswordMaxLength)
            return Task.FromResult(IdentityResult.Failed(new IdentityError { Code = "PasswordLength", Description = PasswordHint }));

        if (password.Any(character => character is < ' ' or > '~'))
            return Task.FromResult(IdentityResult.Failed(new IdentityError
            {
                Code = "PasswordCharacters",
                Description = "Mật khẩu chỉ dùng ký tự bàn phím ASCII. Không dùng dấu tiếng Việt, emoji, tab hoặc xuống dòng."
            }));

        return Task.FromResult(IdentityResult.Success);
    }
}

public sealed class SchoolIdentityErrors : IdentityErrorDescriber
{
    public override IdentityError InvalidUserName(string? userName) =>
        Describe(nameof(InvalidUserName), SchoolAccountRules.UsernameHint);

    public override IdentityError DuplicateUserName(string userName) =>
        Describe(nameof(DuplicateUserName), "Tên tài khoản đã được sử dụng.");

    public override IdentityError PasswordTooShort(int length) =>
        Describe(nameof(PasswordTooShort), $"Mật khẩu cần ít nhất {length} ký tự.");

    public override IdentityError PasswordRequiresDigit() =>
        Describe(nameof(PasswordRequiresDigit), "Mật khẩu cần ít nhất một chữ số.");

    public override IdentityError PasswordRequiresLower() =>
        Describe(nameof(PasswordRequiresLower), "Mật khẩu cần ít nhất một chữ thường.");

    public override IdentityError PasswordRequiresUpper() =>
        Describe(nameof(PasswordRequiresUpper), "Mật khẩu cần ít nhất một chữ hoa.");

    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Describe(nameof(PasswordRequiresNonAlphanumeric), "Mật khẩu cần ít nhất một ký tự ngoài chữ và số, ví dụ ! hoặc @.");

    private static IdentityError Describe(string code, string description) => new() { Code = code, Description = description };
}
