using System;
using System.ComponentModel.DataAnnotations;

namespace Aviato.Models
{
    public class SongRecord
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string UserName { get; set; } = string.Empty;

        [Required]
        public string SongName { get; set; } = string.Empty;

        public string Artists { get; set; } = string.Empty;

        public string? SpotifyUrl { get; set; }

        public DateTime RetrievedAt { get; set; } = DateTime.UtcNow;

        public string? UserNotes { get; set; } = string.Empty;
    }
}

