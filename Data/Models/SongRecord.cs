using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Aviato.Data.Models
{
    [Table("SongRecords")]
    public class SongRecord
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string UserName { get; set; } = string.Empty;

        [Required]
        [MaxLength(300)]
        public string SongName { get; set; } = string.Empty;

        [Required]
        [MaxLength(500)]
        public string Artists { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? SpotifyUrl { get; set; }

        [Required]
        public DateTime RetrievedAt { get; set; } = DateTime.UtcNow;
        public string? UserNotes { get; set; }
    }
}
