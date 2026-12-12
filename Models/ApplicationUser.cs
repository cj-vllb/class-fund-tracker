using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace ClassFundTracker.Models
{
    // Our custom Identity user. It maps to the existing AspNetUsers table.
    public class ApplicationUser : IdentityUser
    {
        [Required]
        [StringLength(100)]
        public string FullName { get; set; } = string.Empty;

        // Profile: optional, e.g. "BSCS 2-1" or a department. Blank for non-students.
        [StringLength(50)]
        public string? Section { get; set; }

        // Profile picture: relative path under wwwroot, e.g. "uploads/profiles/{userId}/{guid}.png".
        // Null means "use the default avatar icon".
        [StringLength(260)]
        public string? ProfileImagePath { get; set; }

        // Profile (all optional, descriptive only). Position is just text shown on the profile:
        // it never grants permissions or changes the user's Identity roles / group roles.
        [StringLength(50)]
        public string? Nickname { get; set; }

        [StringLength(300)]
        public string? ShortDescription { get; set; }

        [StringLength(100)]
        public string? PositionDescription { get; set; }
    }
}