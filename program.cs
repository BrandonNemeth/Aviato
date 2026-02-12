using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using dotenv.net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.EntityFrameworkCore;
using Aviato.Data;
using Aviato.Services.Recommendations;
using Aviato.Services;

var builder = WebApplication.CreateBuilder(args);

// Optional .env loader (development convenience)
// Optional .env loader (development convenience)
try
{
    var envPath = System.IO.Path.Combine(builder.Environment.ContentRootPath, ".env");
    if (System.IO.File.Exists(envPath))
    {
        DotEnv.Load(); // NUEVO: Usamos el método de carga de dotenv.net
        Console.WriteLine($".env loaded using dotenv.net from {envPath}");
    }
    else
    {
        Console.WriteLine(".env not found; skipping .env loading");
    }
}
catch (Exception ex)
{
    Console.WriteLine("Failed to load .env file with dotenv.net: " + ex.Message);
}

// --- Configuration / constants ---
const string spotifyScheme = "Spotify";
const string callbackPath = "/signin-spotify"; // must match Spotify dashboard redirect exactly

// Prefer environment variables set via .env or host; fall back to appsettings
var clientId = Environment.GetEnvironmentVariable("Authentication__Spotify__ClientId") ?? builder.Configuration["Authentication:Spotify:ClientId"];
var clientSecret = Environment.GetEnvironmentVariable("Authentication__Spotify__ClientSecret") ?? builder.Configuration["Authentication:Spotify:ClientSecret"];

if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
{
    var msg = @"Spotify ClientId/ClientSecret are not configured.
Provide them via environment variables or in appsettings.json (not recommended for production).

Environment variable names:
  Authentication__Spotify__ClientId
  Authentication__Spotify__ClientSecret

See Spotify Developer Dashboard => Edit Settings => Redirect URIs.
";
    Console.WriteLine(msg);

}

// --- Services ---
builder.Services.AddControllersWithViews();

// SQLite DbContext registration
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=spotifydata.db";
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));

// Http clients and services
builder.Services.AddHttpClient("spotify", client =>
{
    client.BaseAddress = new Uri("https://api.spotify.com/v1/");
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
});

// Register InsightService and RecommendationService
builder.Services.AddScoped<Aviato.Services.IInsightService, Aviato.Services.InsightService>();
builder.Services.AddScoped<Aviato.Services.Recommendations.IRecommendationService, Aviato.Services.Recommendations.RecommendationService>();

// Authentication: Cookies + OAuth (Spotify)
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = spotifyScheme;
})
.AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
{
    // Ensure cookie usable across OAuth redirect
    options.Cookie.SameSite = SameSiteMode.None;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
})
.AddOAuth(spotifyScheme, options =>
{
    options.ClientId = clientId ?? "";
    options.ClientSecret = clientSecret ?? "";
    options.CallbackPath = new PathString(callbackPath);

    options.AuthorizationEndpoint = "https://accounts.spotify.com/authorize";
    options.TokenEndpoint = "https://accounts.spotify.com/api/token";
    options.UserInformationEndpoint = "https://api.spotify.com/v1/me";

    options.Scope.Add("user-top-read");
    options.SaveTokens = true;

    options.ClaimActions.MapJsonKey(ClaimTypes.NameIdentifier, "id");
    options.ClaimActions.MapJsonKey(ClaimTypes.Name, "display_name");
    options.ClaimActions.MapJsonKey("urn:spotify:profile", "uri");
    options.ClaimActions.MapJsonKey("urn:spotify:country", "country");

    if (options.Backchannel == null)
    {
        options.Backchannel = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    }
    options.Backchannel.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

    options.Events = new OAuthEvents
    {
        OnCreatingTicket = async context =>
        {
            try
            {
                string Mask(string? t) => string.IsNullOrEmpty(t) ? "(null)" : (t.Length <= 10 ? t : $"{t.Substring(0, 6)}...{t.Substring(t.Length - 4)}");
                Console.WriteLine($"[OAuth] OnCreatingTicket invoked. AccessTokenLength={(context.AccessToken?.Length ?? 0)}, RefreshTokenPresent={(context.RefreshToken != null)}");
                Console.WriteLine($"[OAuth] AccessToken (masked)={Mask(context.AccessToken)}, RefreshToken (masked)={Mask(context.RefreshToken)}");
            }
            catch (Exception ex) { Console.WriteLine($"[OAuth] Logging failure: {ex.Message}"); }

            var request = new HttpRequestMessage(HttpMethod.Get, context.Options.UserInformationEndpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.AccessToken);

            var response = await context.Backchannel.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.HttpContext.RequestAborted);
            response.EnsureSuccessStatusCode();

            using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            context.RunClaimActions(payload.RootElement);
        },
        OnRemoteFailure = context =>
        {
            try
            {
                var failureMessage = context.Failure?.Message ?? "(no failure message)";
                Console.WriteLine($"[OAuth] OnRemoteFailure invoked. Failure: {failureMessage}");
                if (context.Failure?.InnerException != null)
                {
                    Console.WriteLine($"[OAuth] InnerException: {context.Failure.InnerException.Message}");
                }
            }
            catch (Exception ex) { Console.WriteLine($"[OAuth] OnRemoteFailure logging failure: {ex.Message}"); }

            context.Response.Redirect("/");
            context.HandleResponse();
            return Task.CompletedTask;
        }
    };
});

// --- Build app ---
var app = builder.Build();

app.Lifetime.ApplicationStarted.Register(() =>
{
    try
    {
        var addresses = app.Urls?.ToArray() ?? Array.Empty<string>();
        Console.WriteLine();
        Console.WriteLine("=== Spotify OAuth startup information ===");
        Console.WriteLine("Callback path configured in the app: " + callbackPath);
        if (addresses.Length > 0)
        {
            Console.WriteLine("Detected server addresses (register these + callback path in Spotify Dashboard):");
            foreach (var addr in addresses)
            {
                var trimmed = addr.TrimEnd('/');
                Console.WriteLine($"  {trimmed}{callbackPath}");
            }
        }
        else
        {
            Console.WriteLine("No server addresses detected at startup. Common local addresses you may need to register:");
            Console.WriteLine($"  https://127.0.0.1:5234{callbackPath}");
            Console.WriteLine($"  https://127.0.0.1:7260{callbackPath}");
            Console.WriteLine($"  http://127.0.0.1:5234{callbackPath}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine("Warning: could not print server addresses for Spotify redirect guidance: " + ex.Message);
    }
});

// --- HTTP pipeline ---
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}"
);

app.Run();
