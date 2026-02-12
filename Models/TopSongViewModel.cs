using System;
using Aviato.Services.Recommendations;

namespace Aviato.Models
{
    /// <summary>
    /// View model for the user's top song page.
    /// Extended to include recent history, insights and recommendation payloads used by the view.
    /// </summary>
    public class TopSongViewModel
    {
        /// <summary>
        /// The track name, or null if none available.
        /// </summary>
        public string? Name { get; set; }

        /// <summary>
        /// Array of artist names. Defaults to an empty array.
        /// </summary>
        public string[] Artists { get; set; } = Array.Empty<string>();

        /// <summary>
        /// A precomputed/display-friendly artist string (e.g. "Artist A, Artist B").
        /// This is set by the controller but if left empty the UI can fall back to joining <see cref="Artists"/>.
        /// </summary>
        public string ArtistDisplay { get; set; } = string.Empty;

        /// <summary>
        /// External Spotify URL for the track (if available).
        /// </summary>
        public string? SpotifyUrl { get; set; }

        /// <summary>
        /// URL for the album/cover image (if available).
        /// </summary>
        public string? CoverImageUrl { get; set; }

        /// <summary>
        /// Optional error message to show if something went wrong fetching the top track.
        /// </summary>
        public string? ErrorMessage { get; set; }

        /// <summary>
        /// True when a valid song is present (no error and name is set).
        /// </summary>
        public bool HasSong => string.IsNullOrEmpty(ErrorMessage) && !string.IsNullOrWhiteSpace(Name);

        /// <summary>
        /// Recent saved song records for the current user (from the DB).
        /// Uses the data model type from the data project to avoid ambiguity with any UI-only SongRecord.
        /// </summary>
        public Aviato.Data.Models.SongRecord[] RecentHistory { get; set; } = Array.Empty<Aviato.Data.Models.SongRecord>();

        /// <summary>
        /// True when the currently-displayed top song already exists in the user's saved history.
        /// </summary>
        public bool IsSaved { get; set; } = false;
        /// <summary>
        /// The user's optional note/comment for the current song if it's already saved.
        /// </summary>
        public string? UserNote { get; set; } // <-- AGREGAR

        /// <summary>
        /// Optional insights package aggregated for Top1 and Top5; the view renders this if present.
        /// </summary>
        public InsightsPackage? InsightsPackage { get; set; }

        /// <summary>
        /// Optional recommendation payload returned from the recommendation service.
        /// </summary>
        public RecommendationResult? RecommendationResult { get; set; }

        /// <summary>
        /// Returns a display-friendly artist string: prefers <see cref="ArtistDisplay"/> when set,
        /// otherwise joins <see cref="Artists"/>.
        /// </summary>
        public string GetArtistDisplay()
        {
            if (!string.IsNullOrWhiteSpace(ArtistDisplay))
            {
                return ArtistDisplay;
            }

            return (Artists != null && Artists.Length > 0) ? string.Join(", ", Artists) : "(unknown)";
        }
    }
}
