
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using Aviato.Models;
using Microsoft.Extensions.Logging;

namespace Aviato.Services
{
    /// <summary>
    /// Simple insight service that produces human-friendly, small summaries for a user's
    /// top track and top-5 tracks using Spotify's audio-features and track metadata.
    ///
    /// This implementation is intentionally lightweight:
    /// - It prefers the audio-features endpoint to compute valence/energy/danceability based
    ///   summaries but falls back to using track popularity when audio features are unavailable.
    /// - It never throws; on transient errors it returns an InsightsPackage with empty content.
    /// - Consumers can call <see cref="GenerateInsightsAsync"/> with an array of track ids
    ///   (first element should be the user's top track when available).
    /// </summary>
    public interface IInsightService
    {
        /// <summary>
        /// Generate a small InsightsPackage for the provided track ids.
        /// - `trackIds` may be empty; the method will return an empty package in that case.
        /// - If an accessToken is provided, it will be used for calls to Spotify.
        /// </summary>
        Task<InsightsPackage> GenerateInsightsAsync(string? userName, IEnumerable<string> trackIds, string? accessToken = null);
    }

    public class InsightService : IInsightService
    {
        private readonly IHttpClientFactory _httpFactory;
        private readonly ILogger<InsightService> _logger;

        public InsightService(IHttpClientFactory httpFactory, ILogger<InsightService> logger)
        {
            _httpFactory = httpFactory ?? throw new ArgumentNullException(nameof(httpFactory));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<InsightsPackage> GenerateInsightsAsync(string? userName, IEnumerable<string> trackIds, string? accessToken = null)
        {
            var package = new InsightsPackage();

            try
            {
                var ids = (trackIds ?? Array.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToArray();
                if (ids.Length == 0)
                {
                    // Nothing to analyze
                    return package;
                }

                // We'll attempt to fetch audio-features for up to 5 tracks in a single call.
                var spotifyClient = _httpFactory.CreateClient("spotify");
                if (!string.IsNullOrEmpty(accessToken))
                {
                    spotifyClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                }

                var idsParam = string.Join(',', ids.Take(5));
                var afResult = await TryGetAsync(spotifyClient, $"audio-features?ids={Uri.EscapeDataString(idsParam)}");

                if (afResult != null)
                {
                    try
                    {
                        var root = JsonDocument.Parse(afResult);
                        if (root.RootElement.TryGetProperty("audio_features", out var arr) && arr.ValueKind == JsonValueKind.Array)
                        {
                            var features = new List<JsonElement>();
                            foreach (var el in arr.EnumerateArray())
                            {
                                if (el.ValueKind == JsonValueKind.Object)
                                    features.Add(el);
                            }

                            // Top1 insight (first id)
                            if (features.Count > 0)
                            {
                                var first = features[0];
                                package.Top1 = BuildInsightForSingleTrack(first);
                            }

                            // Top5 aggregated
                            if (features.Count > 0)
                            {
                                package.Top5 = BuildInsightForMultipleTracks(features);
                            }

                            return package;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Failed to parse audio-features response; falling back to tracks metadata.");
                        // fall through to tracks-based fallback
                    }
                }

                // If we reach here, audio-features weren't available or parsing failed.
                // Fallback: fetch tracks metadata (popularity) and derive coarse insights.
                var tracksResult = await TryGetAsync(spotifyClient, $"tracks?ids={Uri.EscapeDataString(idsParam)}");
                if (tracksResult != null)
                {
                    try
                    {
                        using var root = JsonDocument.Parse(tracksResult);
                        if (root.RootElement.TryGetProperty("tracks", out var trEl) && trEl.ValueKind == JsonValueKind.Array)
                        {
                            var parsed = new List<JsonElement>();
                            foreach (var t in trEl.EnumerateArray())
                            {
                                if (t.ValueKind == JsonValueKind.Object)
                                    parsed.Add(t);
                            }

                            if (parsed.Count > 0)
                            {
                                package.Top1 = BuildInsightFromTrackMetadata(parsed[0]);
                                package.Top5 = BuildInsightFromMultipleTrackMetadata(parsed);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Failed to parse tracks response; returning empty insights.");
                    }
                }

                return package;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error while generating insights");
                return package;
            }
        }

        private InsightsSection BuildInsightForSingleTrack(JsonElement audioFeature)
        {
            var sec = new InsightsSection();

            try
            {
                // Extract numeric features when present
                decimal? valence = TryGetDecimal(audioFeature, "valence");
                decimal? energy = TryGetDecimal(audioFeature, "energy");
                decimal? dance = TryGetDecimal(audioFeature, "danceability");
                decimal? tempo = TryGetDecimal(audioFeature, "tempo");

                var bullets = new List<string>();

                if (valence.HasValue)
                {
                    var v = valence.Value;
                    if (v >= 0.75m) bullets.Add("Mood: very upbeat / positive");
                    else if (v >= 0.5m) bullets.Add("Mood: generally upbeat");
                    else if (v >= 0.25m) bullets.Add("Mood: somewhat melancholic");
                    else bullets.Add("Mood: notably sad or introspective");
                }

                if (energy.HasValue)
                {
                    var e = energy.Value;
                    if (e >= 0.75m) bullets.Add("Energy: high (energetic, driving)");
                    else if (e >= 0.5m) bullets.Add("Energy: moderate");
                    else bullets.Add("Energy: low / mellow");
                }

                if (dance.HasValue)
                {
                    var d = dance.Value;
                    if (d >= 0.7m) bullets.Add("Danceability: very danceable");
                    else if (d >= 0.45m) bullets.Add("Danceability: moderately danceable");
                    else bullets.Add("Danceability: not very danceable");
                }

                if (tempo.HasValue)
                {
                    var t = tempo.Value;
                    bullets.Add($"Tempo: approximately {Math.Round(t)} BPM");
                }

                sec.Summary = bullets.Count > 0 ? string.Join(". ", bullets.Take(2)) + "." : "No detailed audio-features available.";
                sec.Insights = bullets.ToArray();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to build Top1 insight from audio-features.");
                sec.Summary = "No insights available for this track.";
                sec.Insights = Array.Empty<string>();
            }

            return sec;
        }

        private InsightsSection BuildInsightForMultipleTracks(List<JsonElement> features)
        {
            var sec = new InsightsSection();
            try
            {
                var vals = new List<decimal>();
                var energies = new List<decimal>();
                var dances = new List<decimal>();

                foreach (var f in features)
                {
                    if (TryGetDecimal(f, "valence") is decimal v) vals.Add(v);
                    if (TryGetDecimal(f, "energy") is decimal e) energies.Add(e);
                    if (TryGetDecimal(f, "danceability") is decimal d) dances.Add(d);
                }

                var bullets = new List<string>();
                if (vals.Count > 0)
                {
                    var avgV = vals.Average();
                    bullets.Add($"Avg mood (valence) across top tracks: {Math.Round(avgV, 2)}");
                }
                if (energies.Count > 0)
                {
                    var avgE = energies.Average();
                    bullets.Add($"Avg energy: {Math.Round(avgE, 2)}");
                }
                if (dances.Count > 0)
                {
                    var avgD = dances.Average();
                    bullets.Add($"Avg danceability: {Math.Round(avgD, 2)}");
                }

                // Human-friendly interpretation
                if (vals.Count > 0)
                {
                    var avgV = vals.Average();
                    if (avgV >= 0.7m) bullets.Add("Generally positive / upbeat taste");
                    else if (avgV >= 0.4m) bullets.Add("Mix of moods with a slight upbeat lean");
                    else bullets.Add("Tends toward more melancholic / introspective choices");
                }

                sec.Summary = bullets.Count > 0 ? string.Join(". ", bullets.Take(2)) + "." : "No aggregated insights available.";
                sec.Insights = bullets.ToArray();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to build Top5 insights from audio-features.");
                sec.Summary = "No aggregated insights available.";
                sec.Insights = Array.Empty<string>();
            }

            return sec;
        }

        private InsightsSection BuildInsightFromTrackMetadata(JsonElement track)
        {
            var sec = new InsightsSection();
            try
            {
                var bullets = new List<string>();
                if (track.TryGetProperty("popularity", out var popEl) && popEl.ValueKind == JsonValueKind.Number && popEl.TryGetInt32(out var pop))
                {
                    bullets.Add($"Popularity: {pop}/100 (Spotify popularity metric)");
                    if (pop >= 70) bullets.Add("This is a widely popular track");
                    else if (pop >= 40) bullets.Add("Moderately popular");
                    else bullets.Add("Relatively niche or less played");
                }

                sec.Summary = bullets.Count > 0 ? string.Join(". ", bullets.Take(1)) + "." : "No metadata-based insights available.";
                sec.Insights = bullets.ToArray();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to build single-track insight from metadata.");
                sec.Summary = "No insights available.";
                sec.Insights = Array.Empty<string>();
            }

            return sec;
        }

        private InsightsSection BuildInsightFromMultipleTrackMetadata(List<JsonElement> tracks)
        {
            var sec = new InsightsSection();
            try
            {
                var bullets = new List<string>();
                var pops = new List<int>();

                foreach (var t in tracks)
                {
                    if (t.TryGetProperty("popularity", out var popEl) && popEl.ValueKind == JsonValueKind.Number && popEl.TryGetInt32(out var pop))
                        pops.Add(pop);
                }

                if (pops.Count > 0)
                {
                    var avg = Math.Round(pops.Average(), 1);
                    bullets.Add($"Avg popularity of top tracks: {avg}/100");
                    if (avg >= 70) bullets.Add("Your top tracks are generally mainstream/popular");
                    else if (avg >= 40) bullets.Add("You listen to a mix of popular and less-known tracks");
                    else bullets.Add("You often listen to less mainstream tracks");
                }

                sec.Summary = bullets.Count > 0 ? string.Join(". ", bullets.Take(1)) + "." : "No aggregated metadata insights available.";
                sec.Insights = bullets.ToArray();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to build aggregated metadata insights.");
                sec.Summary = "No insights available.";
                sec.Insights = Array.Empty<string>();
            }

            return sec;
        }

        private static decimal? TryGetDecimal(JsonElement el, string propName)
        {
            try
            {
                if (el.TryGetProperty(propName, out var p) && p.ValueKind == JsonValueKind.Number)
                {
                    if (p.TryGetDecimal(out var d)) return d;
                    if (p.TryGetDouble(out var dbl)) return (decimal)dbl;
                }
            }
            catch { }
            return null;
        }

        private async Task<string?> TryGetAsync(HttpClient client, string url)
        {
            try
            {
                var resp = await client.GetAsync(url);
                var body = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode)
                {
                    _logger.LogDebug("Spotify request to {Url} returned {Status}. Body: {Body}", url, (int)resp.StatusCode, body);
                    return null;
                }
                return body;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "HTTP request failed for {Url}", url);
                return null;
            }
        }
    }
}
