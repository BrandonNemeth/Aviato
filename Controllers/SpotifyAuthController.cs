using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Aviato.Models;
using Aviato.Data;
using Aviato.Data.Models;
using Aviato.Services.Recommendations;

namespace Aviato.Controllers
{
    [Route("[controller]/[action]")]
    public class SpotifyAuthController : Controller
    {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<SpotifyAuthController> _logger;
        private readonly AppDbContext _db;
        private readonly IRecommendationService _recommendationService;

        public SpotifyAuthController(IHttpClientFactory httpClientFactory, ILogger<SpotifyAuthController> logger, AppDbContext db, IRecommendationService recommendationService)
        {
            _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _recommendationService = recommendationService ?? throw new ArgumentNullException(nameof(recommendationService));
        }

        [HttpGet]
        public IActionResult Login(string? returnUrl = "/")
        {
            var props = new Microsoft.AspNetCore.Authentication.AuthenticationProperties
            {
                RedirectUri = returnUrl ?? "/"
            };
            return Challenge(props, "Spotify");
        }

        [Authorize]
        [HttpGet]
        public async Task<IActionResult> TopSong()
        {
            try
            {
                var accessToken = await HttpContext.GetTokenAsync("access_token");
                if (string.IsNullOrEmpty(accessToken))
                {
                    _logger.LogWarning("Access token missing");
                    var returnUrl = Url.Action("TopSong", "SpotifyAuth") ?? "/";
                    return RedirectToAction("Login", "SpotifyAuth", new { returnUrl });
                }

                var client = _httpClientFactory.CreateClient("spotify");
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

                using var response = await client.GetAsync("me/top/tracks?limit=1");
                var body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Spotify API returned non-success status {StatusCode}: {Body}", response.StatusCode, body);
                    return View("TopSong", new TopSongViewModel { ErrorMessage = $"Spotify API returned {(int)response.StatusCode}" });
                }

                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("items", out var items) && items.GetArrayLength() > 0)
                {
                    var first = items[0];

                    var name = first.GetProperty("name").GetString() ?? "(unknown)";
                    var artists = first.GetProperty("artists")
                                       .EnumerateArray()
                                       .Select(a => a.GetProperty("name").GetString() ?? string.Empty)
                                       .Where(s => !string.IsNullOrWhiteSpace(s))
                                       .ToArray();
                    var artistStr = artists.Length > 0 ? string.Join(", ", artists) : "(unknown)";

                    string? spotifyUrl = null;
                    if (first.TryGetProperty("external_urls", out var external) && external.TryGetProperty("spotify", out var spotify))
                    {
                        spotifyUrl = spotify.GetString();
                    }

                    string? coverUrl = null;
                    if (first.TryGetProperty("album", out var album) && album.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array && images.GetArrayLength() > 0)
                    {
                        coverUrl = images[0].GetProperty("url").GetString();
                    }

                    var model = new TopSongViewModel
                    {
                        Name = name,
                        Artists = artists,
                        ArtistDisplay = artistStr,
                        SpotifyUrl = spotifyUrl,
                        CoverImageUrl = coverUrl
                    };

                    // Load history
                    try
                    {
                        var userName = User.Identity?.Name ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "(unknown)";
                        var recent = _db.SongRecords
                                        .Where(s => s.UserName == userName)
                                        .OrderByDescending(s => s.RetrievedAt)
                                        .Take(10)
                                        .ToArray();
                        // Store history and saved state on the strongly-typed view model so the view can
                        // access them without relying on ViewData.
                        model.RecentHistory = recent;
                        var existingRecord = recent.FirstOrDefault(r => string.Equals(r.SpotifyUrl, spotifyUrl, StringComparison.OrdinalIgnoreCase));
                        model.IsSaved = existingRecord != null;
                        model.UserNote = existingRecord?.UserNotes;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Could not load user history from DB");
                    }

                    // Bloque de recomendaciones eliminado para optimizar la carga inicial.
                    // La nueva acción GetRecommendations() se encargará de esto.

                    return View("TopSong", model);
                }

                return View("TopSong", new TopSongViewModel { ErrorMessage = "No top tracks found for this user." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while fetching top song from Spotify.");
                return View("TopSong", new TopSongViewModel { ErrorMessage = "An error occurred while fetching top song." });
            }
        }

        [Authorize]
        [HttpGet] // NUEVA ACCIoN para las recomendaciones
        //[ValidateAntiForgeryToken]
        public async Task<IActionResult> GetRecommendations()
        {
            try
            {
                var accessToken = await HttpContext.GetTokenAsync("access_token");
                if (string.IsNullOrEmpty(accessToken))
                {
                    // Devuelve un resultado estructurado de error para el cliente.
                    return Json(new RecommendationResult { Success = false, Messages = new[] { "Authentication token missing." } });
                }

                // Se llama al servicio de recomendación, que es la operación costosa.
                var recResult = await _recommendationService.RecommendAsync(User.Identity?.Name ?? string.Empty, accessToken, maxSeeds: 5, recommendationLimit: 20);

                // Se devuelve el resultado como JSON.
                return Json(recResult);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while fetching recommendations from Spotify.");
                return Json(new RecommendationResult { Success = false, Messages = new[] { "An unexpected error occurred while generating recommendations." } });
            }
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveTopSong([FromForm] string songName, [FromForm] string artists, [FromForm] string? spotifyUrl, [FromForm] string? userNotes)
        {
            try
            {
                var userName = User.Identity?.Name ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "(unknown)";

                var record = new Aviato.Data.Models.SongRecord
                {
                    UserName = userName,
                    SongName = songName ?? "(unknown)",
                    Artists = artists ?? string.Empty,
                    SpotifyUrl = spotifyUrl,
                    RetrievedAt = DateTime.UtcNow,
                    UserNotes = userNotes 
                };

                _db.SongRecords.Add(record);
                await _db.SaveChangesAsync();

                //TempData["SaveSuccess"] = "Top song saved successfully!";

                return RedirectToAction("TopSong");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save top song to DB");
                TempData["SaveError"] = "No se pudo guardar la cancion. Intenta de nuevo.";
                return RedirectToAction("TopSong");
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync();
            return RedirectToAction("Index", "Home");
        }
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveRecommendation([FromForm] string songName, [FromForm] string artists, [FromForm] string? spotifyUrl, [FromForm] string? userNotes)
        {
            try
            {
                var userName = User.Identity?.Name ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "(unknown)";

                var record = new Aviato.Data.Models.SongRecord
                {
                    UserName = userName,
                    SongName = songName ?? "(unknown)",
                    Artists = artists ?? string.Empty,
                    SpotifyUrl = spotifyUrl,
                    RetrievedAt = DateTime.UtcNow,
                    UserNotes = userNotes
                };

                _db.SongRecords.Add(record);
                await _db.SaveChangesAsync();

                // Retorna un JSON para ser consumido por la llamada AJAX
                return Json(new { success = true, message = $"Successfully saved: {songName}" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save recommended song to DB");
                return Json(new { success = false, message = "Failed to save recommendation: An unexpected error occurred." });
            }
        }
    }
}