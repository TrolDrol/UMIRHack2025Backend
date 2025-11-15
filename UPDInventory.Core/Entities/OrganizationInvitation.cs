using System.ComponentModel.DataAnnotations;

namespace UPDInventory.Core.Entities
{
    public class OrganizationInvitation
    {
        public int Id { get; set; }
        
        [Required]
        public int OrganizationId { get; set; }
        public Organization Organization { get; set; } = null!;
        
        [Required]
        [MaxLength(100)]
        public string Token { get; set; } = string.Empty;
        
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime ExpiresAt { get; set; }
        public bool IsUsed { get; set; } = false;
        
        public int? UsedByUserId { get; set; }
        public User? UsedBy { get; set; }
        public DateTime? UsedAt { get; set; }
    }
}