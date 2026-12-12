using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.ViewModels;

// Data for the Edit Profile page.
// Rules for FullName / Section live here; password and image rules are checked
// in ProfileController because they depend on the signed-in user.
public class EditProfileViewModel
{
    // Display only. Never read back from the form.
    public string? Email { get; set; }

    [Required(ErrorMessage = "Name is required.")]
    [StringLength(100, ErrorMessage = "Name must be 100 characters or fewer.")]
    public string FullName { get; set; } = string.Empty;

    [StringLength(50, ErrorMessage = "Section must be 50 characters or fewer.")]
    public string? Section { get; set; }

    // Optional, descriptive only. Position never grants permissions or changes roles.
    [StringLength(50, ErrorMessage = "Nickname must be 50 characters or fewer.")]
    public string? Nickname { get; set; }

    [StringLength(300, ErrorMessage = "Short description must be 300 characters or fewer.")]
    public string? ShortDescription { get; set; }

    [StringLength(100, ErrorMessage = "Position must be 100 characters or fewer.")]
    public string? PositionDescription { get; set; }

    // Where the Back button goes. Only ever a local URL (checked in ProfileController).
    public string? BackUrl { get; set; }

    public IFormFile? ProfileImage { get; set; }
    public string? CurrentProfileImageUrl { get; set; }

    // All three are optional as a group: leave them empty to keep the current password.
    public string? CurrentPassword { get; set; }
    public string? NewPassword { get; set; }
    public string? ConfirmPassword { get; set; }
}

// Data for the avatar dropdown in the top bar.
public class ProfileMenuViewModel
{
    public string FullName { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }

    // The notification bell that sits beside the avatar.
    public int UnreadCount { get; set; }
    public List<NotificationItemViewModel> RecentNotifications { get; set; } = new List<NotificationItemViewModel>();

    // Where "Mark all as read" returns to (the current page). null = the Notifications page.
    public string? ReturnUrl { get; set; }
}

// Data for the _PasswordField partial (input + show/hide eye + error line).
public record PasswordFieldViewModel(string Name, string Label, string Autocomplete, bool HasRequiredHint = false);
