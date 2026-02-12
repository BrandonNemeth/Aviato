using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Aviato.Data;
using Aviato.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Aviato.Services.Recommendations
{
    public class RecommendationItem
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string[] Artists { get; set; } = Array.Empty<string>();
        public string? AlbumName { get; set; }
        public string? SpotifyUrl { get; set; }
        public string? PreviewUrl { get; set; }
    }

    public class RecommendationResult
    {
        public bool Success { get; set; } = true;
        public string[] Messages { get; set; } = Array.Empty<string>();
        public RecommendationItem[] Recommendations { get; set; } = Array.Empty<RecommendationItem>();
    }

    public interface IRecommendationService
    {
        Task<RecommendationResult> RecommendAsync(string userName, string? accessToken = null, int maxSeeds = 5, int recommendationLimit = 20);
    }

    public class RecommendationService : IRecommendationService
    {
        private readonly IHttpClientFactory _httpFactory;
        private readonly AppDbContext _db;
        private readonly ILogger<RecommendationService> _logger;

        public RecommendationService(IHttpClientFactory httpFactory, AppDbContext db, ILogger<RecommendationService> logger)
        {
            _httpFactory = httpFactory ?? throw new ArgumentNullException(nameof(httpFactory));
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<RecommendationResult> RecommendAsync(string userName, string? accessToken = null, int maxSeeds = 5, int recommendationLimit = 20)
        {
            var messages = new List<string>();
            try
            {
                // 1) Collect seeds (saved records and user's top tracks as fallback)
                var records = await _db.SongRecords
                    .Where(s => s.UserName == userName)
                    .OrderByDescending(s => s.RetrievedAt)
                    .Take(maxSeeds)
                    .ToListAsync();

                var seedTrackIds = new List<string>();
                var artistIds = new List<string>();
                var seedGenres = new List<string>();

                static string? ExtractIdFromSpotifyUrl(string? raw)
                {
                    if (string.IsNullOrWhiteSpace(raw)) return null;
                    raw = raw.Trim();

                    if (raw.StartsWith("spotify:track:", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = raw.Split(':', StringSplitOptions.RemoveEmptyEntries);
                        return parts.Length >= 3 ? parts[^1] : null;
                    }

                    try
                    {
                        var u = new Uri(raw);
                        var seg = u.Segments?.LastOrDefault()?.Trim('/');
                        if (!string.IsNullOrEmpty(seg))
                        {
                            var qIdx = seg.IndexOf('?');
                            if (qIdx >= 0) seg = seg.Substring(0, qIdx);
                            return seg;
                        }
                    }
                    catch
                    {
                        // ignore
                    }

                    var m = Regex.Match(raw, "[A-Za-z0-9_-]{10,50}");
                    return m.Success ? m.Value : null;
                }

                foreach (var r in records)
                {
                    var id = ExtractIdFromSpotifyUrl(r.SpotifyUrl);
                    if (!string.IsNullOrEmpty(id)) seedTrackIds.Add(id);
                }

                if (seedTrackIds.Count == 0 && !string.IsNullOrEmpty(accessToken))
                {
                    try
                    {
                        var client = _httpFactory.CreateClient("spotify");
                        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                        var resp = await client.GetAsync($"me/top/tracks?limit={maxSeeds}&time_range=medium_term");
                        var body = await resp.Content.ReadAsStringAsync();
                        if (resp.IsSuccessStatusCode)
                        {
                            using var doc = JsonDocument.Parse(body);
                            if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var el in items.EnumerateArray())
                                {
                                    if (el.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                                        seedTrackIds.Add(idEl.GetString()!);
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Failed to get /me/top/tracks for seeds");
                    }
                }

                seedTrackIds = seedTrackIds.Distinct().Take(5).ToList();

                // 2) Use tracks to collect artist ids and then artist genres
                if (seedTrackIds.Count > 0)
                {
                    try
                    {
                        var client = _httpFactory.CreateClient("spotify");
                        if (!string.IsNullOrEmpty(accessToken))
                            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

                        var chunk = string.Join(',', seedTrackIds);
                        var resp = await client.GetAsync($"tracks?ids={chunk}");
                        var body = await resp.Content.ReadAsStringAsync();
                        if (resp.IsSuccessStatusCode)
                        {
                            using var doc = JsonDocument.Parse(body);
                            if (doc.RootElement.TryGetProperty("tracks", out var trEl) && trEl.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var tr in trEl.EnumerateArray())
                                {
                                    if (tr.TryGetProperty("artists", out var aEl) && aEl.ValueKind == JsonValueKind.Array)
                                    {
                                        foreach (var a in aEl.EnumerateArray())
                                        {
                                            if (a.TryGetProperty("id", out var aid) && aid.ValueKind == JsonValueKind.String)
                                                artistIds.Add(aid.GetString()!);
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Failed to fetch track metadata for seeds");
                    }
                }

                artistIds = artistIds.Distinct().Take(10).ToList();

                // 3) Fetch artist metadata to aggregate genres (seed genres)
                if (artistIds.Count > 0)
                {
                    try
                    {
                        var client = _httpFactory.CreateClient("spotify");
                        if (!string.IsNullOrEmpty(accessToken))
                            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

                        // chunk artist ids in batches of 50 (API limit)
                        var batch = string.Join(',', artistIds.Take(50));
                        var resp = await client.GetAsync($"artists?ids={batch}");
                        var body = await resp.Content.ReadAsStringAsync();
                        if (resp.IsSuccessStatusCode)
                        {
                            using var doc = JsonDocument.Parse(body);
                            if (doc.RootElement.TryGetProperty("artists", out var arEl) && arEl.ValueKind == JsonValueKind.Array)
                            {
                                var genreCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                                foreach (var a in arEl.EnumerateArray())
                                {
                                    if (a.TryGetProperty("genres", out var gEl) && gEl.ValueKind == JsonValueKind.Array)
                                    {
                                        foreach (var gg in gEl.EnumerateArray())
                                        {
                                            if (gg.ValueKind == JsonValueKind.String)
                                            {
                                                var g = gg.GetString()!;
                                                if (!string.IsNullOrWhiteSpace(g))
                                                    genreCounts[g] = genreCounts.TryGetValue(g, out var c) ? c + 1 : 1;
                                            }
                                        }
                                    }
                                }
                                seedGenres = genreCounts.OrderByDescending(kv => kv.Value).Take(5).Select(kv => kv.Key).ToList();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Failed to fetch artists metadata for genres");
                    }
                }

                // If no genres found, fallback to artists' related genres via related-artists (best-effort)
                if (seedGenres.Count == 0 && artistIds.Count > 0)
                {
                    try
                    {
                        var client = _httpFactory.CreateClient("spotify");
                        if (!string.IsNullOrEmpty(accessToken))
                            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

                        var relatedGenres = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        foreach (var aid in artistIds.Take(5))
                        {
                            try
                            {
                                var rResp = await client.GetAsync($"artists/{aid}/related-artists");
                                var rBody = await rResp.Content.ReadAsStringAsync();
                                if (!rResp.IsSuccessStatusCode) continue;
                                using var rDoc = JsonDocument.Parse(rBody);
                                if (rDoc.RootElement.TryGetProperty("artists", out var rAr) && rAr.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var ar in rAr.EnumerateArray())
                                    {
                                        if (ar.TryGetProperty("genres", out var gEl) && gEl.ValueKind == JsonValueKind.Array)
                                        {
                                            foreach (var gg in gEl.EnumerateArray())
                                            {
                                                if (gg.ValueKind == JsonValueKind.String)
                                                {
                                                    var g = gg.GetString()!;
                                                    if (!string.IsNullOrWhiteSpace(g))
                                                        relatedGenres[g] = relatedGenres.TryGetValue(g, out var c) ? c + 1 : 1;
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                            catch { /* continue */ }
                        }

                        if (relatedGenres.Count > 0)
                            seedGenres = relatedGenres.OrderByDescending(kv => kv.Value).Take(5).Select(kv => kv.Key).ToList();
                    }
                    catch { /* ignore */ }
                }

                // 4) Build candidate tracks using:
                //    - artists' top-tracks (for the seed artists and related artists)
                //    - search by genre (for each seed genre)
                var clientForCandidates = _httpFactory.CreateClient("spotify");
                if (!string.IsNullOrEmpty(accessToken))
                    clientForCandidates.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

                var candidates = new Dictionary<string, (RecommendationItem item, int popularity)>(StringComparer.OrdinalIgnoreCase);
                string market = "US"; // genre-based behavior often benefits from market; can be made configurable

                // Collect top tracks from seed artists and related artists
                var expandedArtistIds = new List<string>(artistIds);
                try
                {
                    foreach (var aid in artistIds.Take(10))
                    {
                        try
                        {
                            var relResp = await clientForCandidates.GetAsync($"artists/{aid}/related-artists");
                            var relBody = await relResp.Content.ReadAsStringAsync();
                            if (!relResp.IsSuccessStatusCode) continue;
                            using var relDoc = JsonDocument.Parse(relBody);
                            if (relDoc.RootElement.TryGetProperty("artists", out var relAr) && relAr.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var ar in relAr.EnumerateArray())
                                {
                                    if (ar.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                                    {
                                        var rid = idEl.GetString()!;
                                        if (!expandedArtistIds.Contains(rid))
                                            expandedArtistIds.Add(rid);
                                    }
                                }
                            }
                        }
                        catch { /* ignore related artist failures */ }
                    }
                }
                catch { /* ignore */ }

                // For each expanded artist, fetch top-tracks and add to candidates
                foreach (var aid in expandedArtistIds.Take(20))
                {
                    try
                    {
                        var topResp = await clientForCandidates.GetAsync($"artists/{aid}/top-tracks?market={market}");
                        var topBody = await topResp.Content.ReadAsStringAsync();
                        if (!topResp.IsSuccessStatusCode) continue;
                        using var topDoc = JsonDocument.Parse(topBody);
                        if (topDoc.RootElement.TryGetProperty("tracks", out var tracksEl) && tracksEl.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var t in tracksEl.EnumerateArray())
                            {
                                try
                                {
                                    if (!t.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) continue;
                                    var id = idEl.GetString()!;
                                    if (seedTrackIds.Contains(id)) continue; // skip seeds
                                    var name = t.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString()! : "(unknown)";
                                    var preview = t.TryGetProperty("preview_url", out var pv) && pv.ValueKind == JsonValueKind.String ? pv.GetString() : null;
                                    string? spotifyUrl = null;
                                    if (t.TryGetProperty("external_urls", out var ex) && ex.ValueKind == JsonValueKind.Object && ex.TryGetProperty("spotify", out var sp) && sp.ValueKind == JsonValueKind.String)
                                        spotifyUrl = sp.GetString();
                                    var artistsList = new List<string>();
                                    if (t.TryGetProperty("artists", out var aEl) && aEl.ValueKind == JsonValueKind.Array)
                                    {
                                        foreach (var a in aEl.EnumerateArray())
                                        {
                                            if (a.TryGetProperty("name", out var an) && an.ValueKind == JsonValueKind.String)
                                                artistsList.Add(an.GetString()!);
                                        }
                                    }
                                    var popularity = 0;
                                    if (t.TryGetProperty("popularity", out var popEl) && popEl.ValueKind == JsonValueKind.Number && popEl.TryGetInt32(out var popVal))
                                        popularity = popVal;

                                    if (!candidates.ContainsKey(id))
                                        candidates[id] = (new RecommendationItem { Id = id, Name = name, Artists = artistsList.ToArray(), SpotifyUrl = spotifyUrl, PreviewUrl = preview }, popularity);
                                }
                                catch { /* ignore track parse errors */ }
                            }
                        }
                    }
                    catch { /* ignore artist top-tracks failures */ }
                }

                // 5) Genre-based search: for each seed genre, run a track search and add top results
                foreach (var genre in seedGenres.Take(5))
                {
                    try
                    {
                        // Use simple search by genre term; encode the genre term
                        var q = Uri.EscapeDataString(genre);
                        var searchResp = await clientForCandidates.GetAsync($"search?q=genre:{q}&type=track&limit=50");
                        var searchBody = await searchResp.Content.ReadAsStringAsync();
                        if (!searchResp.IsSuccessStatusCode) continue;
                        using var sDoc = JsonDocument.Parse(searchBody);
                        if (sDoc.RootElement.TryGetProperty("tracks", out var tracksEl) && tracksEl.ValueKind == JsonValueKind.Object)
                        {
                            if (tracksEl.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var t in items.EnumerateArray())
                                {
                                    try
                                    {
                                        if (!t.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) continue;
                                        var id = idEl.GetString()!;
                                        if (seedTrackIds.Contains(id)) continue;
                                        var name = t.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString()! : "(unknown)";
                                        var preview = t.TryGetProperty("preview_url", out var pv) && pv.ValueKind == JsonValueKind.String ? pv.GetString() : null;
                                        string? spotifyUrl = null;
                                        if (t.TryGetProperty("external_urls", out var ex) && ex.ValueKind == JsonValueKind.Object && ex.TryGetProperty("spotify", out var sp) && sp.ValueKind == JsonValueKind.String)
                                            spotifyUrl = sp.GetString();
                                        var artistsList = new List<string>();
                                        if (t.TryGetProperty("artists", out var aEl) && aEl.ValueKind == JsonValueKind.Array)
                                        {
                                            foreach (var a in aEl.EnumerateArray())
                                            {
                                                if (a.TryGetProperty("name", out var an) && an.ValueKind == JsonValueKind.String)
                                                    artistsList.Add(an.GetString()!);
                                            }
                                        }
                                        var popularity = 0;
                                        if (t.TryGetProperty("popularity", out var popEl) && popEl.ValueKind == JsonValueKind.Number && popEl.TryGetInt32(out var popVal))
                                            popularity = popVal;

                                        if (!candidates.ContainsKey(id))
                                            candidates[id] = (new RecommendationItem { Id = id, Name = name, Artists = artistsList.ToArray(), SpotifyUrl = spotifyUrl, PreviewUrl = preview }, popularity);
                                    }
                                    catch { /* ignore */ }
                                }
                            }
                        }
                    }
                    catch { /* silence search failures */ }
                }

                // 6) Select top tracks by popularity, dedupe and return
                var ordered = candidates.Values
                    .OrderByDescending(x => x.popularity)
                    .Select(x => x.item)
                    .Take(Math.Max(1, Math.Min(recommendationLimit, 50)))
                    .ToArray();

                if (ordered.Length == 0)
                {
                    messages.Add("No se encontraron pistas candidatas a partir de géneros/artistas semilla.");
                    return new RecommendationResult { Success = false, Messages = messages.ToArray(), Recommendations = Array.Empty<RecommendationItem>() };
                }


                return new RecommendationResult { Success = true, Messages = messages.ToArray(), Recommendations = ordered };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled exception in RecommendAsync");
                messages.Add("Error inesperado al generar recomendaciones.");
                return new RecommendationResult { Success = false, Messages = messages.ToArray(), Recommendations = Array.Empty<RecommendationItem>() };
            }
        }
    }
}
