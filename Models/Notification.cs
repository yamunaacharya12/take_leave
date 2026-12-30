using System.ComponentModel.DataAnnotations;

namespace Take_Leave.Models
{
    /// <summary>
    /// An in-app notification shown in the bell menu of ONE specific user.
    /// Every row is created by a real event (leave submitted, leave decided,
    /// notice posted, registration waiting...) - nothing here is sample data.
    /// </summary>
    public class Notification
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string UserId { get; set; } = string.Empty;
        public ApplicationUser? User { get; set; }

        [Required]
        [StringLength(150)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [StringLength(1000)]
        public string Message { get; set; } = string.Empty;

        // Leave | Notice | Registration | System
        [StringLength(30)]
        public string Type { get; set; } = "System";

        // Local URL to open when the notification is clicked (e.g. /DepartmentHead/PendingLeaves)
        [StringLength(300)]
        public string? Url { get; set; }

        public bool IsRead { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    }
}
