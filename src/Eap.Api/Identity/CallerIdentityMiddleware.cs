using System.Security.Claims;
using Eap.Api.Contracts;

namespace Eap.Api.Identity;

/// <summary>
/// Établit l'identité de l'appelant sur les routes de données (<c>/agents</c>, <c>/finops</c>, <c>/me</c>) et refuse
/// la requête (401) si elle manque. <c>/health</c>, <c>/auth</c> et la page statique n'exposent rien et restent ouverts.
/// </summary>
public sealed class CallerIdentityMiddleware(RequestDelegate next, AuthOptions auth)
{
    private static readonly string[] ProtectedPrefixes = ["/agents", "/finops", "/me"];

    public async Task InvokeAsync(HttpContext http)
    {
        if (!ProtectedPrefixes.Any(p => http.Request.Path.StartsWithSegments(p)))
        {
            await next(http);
            return;
        }

        var caller = await ResolveAsync(http);
        if (caller is null)
        {
            // Message neutre : on ne dit pas pourquoi l'identité est refusée.
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await http.Response.WriteAsJsonAsync(new ErrorResponse("Authentification requise."));
            return;
        }
        http.SetCaller(caller);
        await next(http);
    }

    private async Task<CallerIdentity?> ResolveAsync(HttpContext http) => auth.Mode switch
    {
        // Développement : tout appelant est administrateur ; il n'y a de toute façon aucune authentification.
        AuthMode.Header => new CallerIdentity(
            http.Request.Headers["X-User-Id"].FirstOrDefault() is { Length: > 0 } u ? u : "anonymous", null, IsAdmin: true),

        AuthMode.Iap => await http.RequestServices.GetRequiredService<IapTokenValidator>()
                .ValidateAsync(http.Request.Headers[IapTokenValidator.HeaderName].FirstOrDefault(), http.RequestAborted)
            is { } iap ? iap with { IsAdmin = auth.IsAdmin(iap.Email) } : null,

        // Cookie de session posé par /auth/login, déchiffré par le middleware d'authentification d'ASP.NET Core.
        AuthMode.Local => http.User.FindFirstValue(ClaimTypes.NameIdentifier) is { Length: > 0 } id
            ? new CallerIdentity(id, null, auth.IsAdmin(id),
                http.RequestServices.GetRequiredService<LocalAccountStore>().DailyTokenLimit(id))
            : null,

        _ => null,
    };
}
