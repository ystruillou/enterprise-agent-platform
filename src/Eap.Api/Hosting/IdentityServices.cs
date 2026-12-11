using System.Security.Claims;
using System.Threading.RateLimiting;
using Eap.Api.Endpoints;
using Eap.Api.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

namespace Eap.Api.Hosting;

/// <summary>Identité des appelants selon le mode : en-tête (développement), IAP (Google Cloud) ou comptes locaux (serveur).</summary>
public static class IdentityServices
{
    public static AuthOptions AddCallerIdentity(this IServiceCollection services, IConfiguration config)
    {
        var auth = config.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
        services.AddSingleton(auth);

        switch (auth.Mode)
        {
            case AuthMode.Iap:
                // Échec au démarrage plutôt qu'un service qui accepterait n'importe quel jeton.
                if (string.IsNullOrWhiteSpace(auth.IapAudience))
                    throw new InvalidOperationException("Auth:IapAudience est obligatoire en mode IAP (/projects/NUMERO/locations/REGION/services/SERVICE).");
                services.AddHttpClient<GoogleIapKeySource>();
                services.AddSingleton<IIapKeySource>(sp => sp.GetRequiredService<GoogleIapKeySource>());
                services.AddSingleton(sp => new IapTokenValidator(sp.GetRequiredService<IIapKeySource>(), auth.IapAudience));
                break;

            case AuthMode.Local:
                AddLocalAccounts(services, auth);
                break;
        }
        return auth;
    }

    private static void AddLocalAccounts(IServiceCollection services, AuthOptions auth)
    {
        services.AddSingleton(new LocalAccountStore(auth.Users));

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = "eap_session";
                o.Cookie.HttpOnly = true;                          // illisible par le JavaScript de la page
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always; // jamais envoyé en HTTP clair
                o.Cookie.SameSite = SameSiteMode.Strict;           // jamais envoyé depuis un autre site (protection CSRF)
                o.ExpireTimeSpan = TimeSpan.FromHours(8);
                o.SlidingExpiration = true;
                // API : un appel non connecté reçoit 401, pas une redirection vers une page de connexion.
                o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
                o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
                o.Events.OnValidatePrincipal = ValidateSessionAsync;
            });

        // Clés de chiffrement du cookie conservées sur disque : les sessions survivent à un redémarrage.
        if (auth.KeysPath is { Length: > 0 } keys)
            services.AddDataProtection().SetApplicationName("enterprise-agent-platform").PersistKeysToFileSystem(new DirectoryInfo(keys));

        // Au plus 10 tentatives de connexion par adresse IP et par 5 minutes : freine les essais de mots de passe.
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(AccountEndpoints.LoginRateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "inconnue",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(5) }));
        });

        // Derrière Caddy (même machine) : l'adresse du client et le HTTPS viennent des en-têtes X-Forwarded-*.
        // Seul le proxy local est cru (valeur par défaut : boucle locale).
        services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);
    }

    /// <summary>Durée maximale d'une session, même active : au-delà, il faut se reconnecter.</summary>
    public static readonly TimeSpan MaxSessionLifetime = TimeSpan.FromHours(12);

    /// <summary>
    /// À chaque requête : la session est refusée si le compte a été retiré, si son mot de passe a changé depuis la
    /// connexion, ou si elle a dépassé <see cref="MaxSessionLifetime"/>.
    /// </summary>
    private static async Task ValidateSessionAsync(CookieValidatePrincipalContext ctx)
    {
        var accounts = ctx.HttpContext.RequestServices.GetRequiredService<LocalAccountStore>();
        var userId = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var stamp = ctx.Principal?.FindFirstValue(AccountEndpoints.SessionStampClaim);
        // Heure de la connexion d'origine, pas la date d'émission du cookie (renouvelée à chaque prolongation).
        var now = ctx.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
        var tooOld = !long.TryParse(ctx.Principal?.FindFirstValue(AccountEndpoints.AuthTimeClaim), out var authTime)
                     || now - DateTimeOffset.FromUnixTimeSeconds(authTime) > MaxSessionLifetime;
        if (userId is null || stamp is null || tooOld || accounts.SessionStamp(userId) != stamp)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }

    public static WebApplication UseCallerIdentity(this WebApplication app, AuthOptions auth)
    {
        if (auth.Mode == AuthMode.Local)
        {
            app.UseForwardedHeaders();
            app.UseAuthentication();
            app.UseRateLimiter();
        }
        app.UseMiddleware<CallerIdentityMiddleware>(auth);
        return app;
    }
}
