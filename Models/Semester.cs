using System.ComponentModel.DataAnnotations;

namespace ClassFundTracker.Models
{
    public class Semester
    {
        public int SemesterId { get; set; }

        public int GroupId { get; set; }
        public Group Group { get; set; } = null!;

        [Required]
        [StringLength(50)]
        public string Name { get; set; } = string.Empty;

        [Required]
        [StringLength(20)]
        public string AcademicYear { get; set; } = string.Empty;

        // DateOnly is stored as a SQL "date" column.
        public DateOnly StartDate { get; set; }
        public DateOnly EndDate { get; set; }

        public bool IsCurrent { get; set; }

        public List<Fund> Funds { get; set; } = new List<Fund>();
    }
}