using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.ViewModels;

public class LoginViewModel
{
    [Required(ErrorMessage = "Enter your email."), EmailAddress(ErrorMessage = "Enter a valid email.")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Enter your password.")]
    public string Password { get; set; } = "";

    public bool RememberMe { get; set; }
    public string? ReturnUrl { get; set; }
}

public class RegisterViewModel
{
    [Required(ErrorMessage = "Enter your name."), StringLength(100)]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "Enter your email."), EmailAddress(ErrorMessage = "Enter a valid email.")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Create a password.")]
    public string Password { get; set; } = "";

    [Compare(nameof(Password), ErrorMessage = "Passwords don’t match.")]
    public string ConfirmPassword { get; set; } = "";

    [Range(typeof(bool), "true", "true", ErrorMessage = "Accept the terms to create an account.")]
    public bool AcceptTerms { get; set; }

    public string? ReturnUrl { get; set; }
}

public class ForgotPasswordViewModel
{
    [Required, EmailAddress]
    public string Email { get; set; } = "";
}

public class ResendVerificationViewModel
{
    [Required(ErrorMessage = "Enter your email."), EmailAddress(ErrorMessage = "Enter a valid email.")]
    public string Email { get; set; } = "";
}

// "Check your email" page shown after registering, after an unverified log-in, or after a resend.
public enum VerifyEmailReason { None, Registered, LoginBlocked, Resent }

public class VerifyEmailViewModel
{
    public string Email { get; set; } = "";
    public VerifyEmailReason Reason { get; set; }
    public string? Message { get; set; }
    public string? Error { get; set; }
}

// Result of opening a verification link.
public enum ConfirmEmailStatus { Confirmed, Invalid }

public class ConfirmEmailViewModel
{
    public ConfirmEmailStatus Status { get; set; }
}

public class ResetPasswordViewModel
{
    [Required, EmailAddress]
    public string Email { get; set; } = "";

    [Required]
    public string Token { get; set; } = "";

    [Required(ErrorMessage = "Create a new password.")]
    public string Password { get; set; } = "";

    [Compare(nameof(Password), ErrorMessage = "Passwords don’t match.")]
    public string ConfirmPassword { get; set; } = "";
}
