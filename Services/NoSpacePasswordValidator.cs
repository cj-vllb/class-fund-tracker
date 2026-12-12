using ClassFundTracker.Models;
using Microsoft.AspNetCore.Identity;

namespace ClassFundTracker.Services;

// Runs in addition to the built-in Identity rules (length, upper, lower, digit, special character).
// Applies everywhere Identity validates a password: registration, reset and change password.
// Existing accounts are unaffected: it only runs when a password is being set.
public class NoSpacePasswordValidator : IPasswordValidator<ApplicationUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
    {
        if (!string.IsNullOrEmpty(password) && password.Any(char.IsWhiteSpace))
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError
            {
                Code = "PasswordContainsSpace",
                Description = "Password cannot contain spaces."
            }));
        }

        return Task.FromResult(IdentityResult.Success);
    }
}
