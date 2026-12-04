using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.ViewModels
{
    public class CreateGroupViewModel
    {
        [Required(ErrorMessage = "Enter a group name.")]
        [StringLength(100, ErrorMessage = "Group name can be at most 100 characters.")]
        [Display(Name = "Group Name")]
        public string Name { get; set; } = string.Empty;

        // Optional. Validated on the server against GroupCategories.All.
        public string? Category { get; set; }

        [StringLength(500, ErrorMessage = "Description can be at most 500 characters.")]
        [Display(Name = "Short Description")]
        public string? Description { get; set; }
    }
}
