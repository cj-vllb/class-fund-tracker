using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.ViewModels
{
    public class JoinGroupViewModel
    {
        [Required(ErrorMessage = "Enter the group code.")]
        [StringLength(20, ErrorMessage = "That code isn't valid. Check it and try again.")]
        [Display(Name = "Group Code")]
        public string JoinCode { get; set; } = string.Empty;
    }
}
