using System.Security.Claims;
using Eap.Api.Contracts;
using Eap.Api.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Eap.Api.Endpoints;

/// <summary>L'utilisateur connecté, et la connexion par identifiant et mot de passe (mode Local).</summary>
public static class AccountEndpoints
{
    public const string LoginRateLimit = "login";
    public const string SessionStampClaim = "eap:session_stamp";
    /// <summary>Heure de connexion (secondes Unix). Contrairement à la date d'émission du cookie, elle n'est pas
    /// renouvelée quand la session est prolongée : c'est elle qui borne la durée totale de la session.</summary>
    public const string AuthTimeClaim = "eap:auth_time";

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder app, AuthOptions auth)
    {
        // L'utilisateur connecté voit sa propre identité ; l'adresse e-mail n'est ni journalisée ni tracée.
        app.MapGet("/me", (HttpContext http) =>
        {
            var caller = http.Caller();
            return new MeResponse(caller.UserId, caller.Email, auth.Mode.ToString(), caller.IsAdmin, caller.DailyTokenLimit);
        });

        if (auth.Mode == AuthMode.Local)
        {
            app.MapPost("/auth/login", LoginAsync).RequireRateLimiting(LoginRateLimit);
            app.MapPost("/auth/logout", async (HttpContext http) =>
            {
                await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.NoContent();
            });
        }
        return app;
    }

    private static async Task<IResult> LoginAsync(LoginRequest request, HttpContext http, LocalAccountStore accounts,
        TimeProvider time, ILogger<LocalAccountStore> logger)
    {
        if (accounts.Authenticate(request.UserId, request.Password) is not { } userId)
        {
            // L'identifiant saisi n'est pas journalisé : ce peut être un mot de passe tapé au mauvais endroit.
            logger.LogWarning("Échec de connexion");
            return Results.Json(new ErrorResponse("Identifiant ou mot de passe incorrect."), statusCode: StatusCodes.Status401Unauthorized);
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId),
                new Claim(SessionStampClaim, accounts.SessionStamp(userId)!),
                new Claim(AuthTimeClaim, time.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        return Results.NoContent();
    }
}
