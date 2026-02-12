using System;

namespace Aviato.Models
{
    /// <summary>
    /// Represents a small collection of human-friendly insights for a track or a small set of tracks.
    /// The view expects an <see cref="InsightsPackage"/> on the model with two sections: Top1 and Top5.
    /// </summary>
    public class InsightsPackage
    {
        /// <summary>
        /// Insights focused on the single top track (Top 1).
        /// </summary>
        public InsightsSection Top1 { get; set; } = new InsightsSection();

        /// <summary>
        /// Insights aggregated over the user's top 5 tracks.
        /// </summary>
        public InsightsSection Top5 { get; set; } = new InsightsSection();

        /// <summary>
        /// Returns true when either Top1 or Top5 contain at least one insight or a non-empty summary.
        /// </summary>
        public bool HasAnyInsights =>
            (Top1 != null && (Top1.HasContent)) ||
            (Top5 != null && (Top5.HasContent));
    }

    /// <summary>
    /// A single named section of insights, including a short summary and a list of bullet insights.
    /// </summary>
    public class InsightsSection
    {
        /// <summary>
        /// A short human-readable summary (one or two sentences) describing the high level takeaway.
        /// </summary>
        public string Summary { get; set; } = string.Empty;

        /// <summary>
        /// Individual human-friendly insight lines (bullet points). May be empty.
        /// </summary>
        public string[] Insights { get; set; } = Array.Empty<string>();

        /// <summary>
        /// Convenience flag indicating there's at least some content to render.
        /// </summary>
        public bool HasContent => !string.IsNullOrWhiteSpace(Summary) || (Insights != null && Insights.Length > 0);
    }
}
