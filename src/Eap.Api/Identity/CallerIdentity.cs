namespace Eap.Api.Identity;

/// <param name="UserId">Identifiant stable (sert aux quotas et aux traces) : jamais l'adresse e-mail.</param>
/// <param name="Email">Adresse de l'utilisateur (mode Iap), renvoyée à lui seul (<c>/me</c>), ni journalisée ni tracée.</param>
/// <param name="IsAdmin">Rôle applicatif : accès au tableau FinOps (consommation de tous les utilisateurs).</param>
/// <param name="DailyTokenLimit">Plafond de tokens par jour du compte (mode Local) ; null : pas de plafond.</param>
public sealed record CallerIdentity(string UserId, string? Email, bool IsAdmin = false, long? DailyTokenLimit = null);

public static class HttpContextIdentityExtensions
{
    /// <summary>Appelant établi par <see cref="CallerIdentityMiddleware"/> ; présent sur toutes les routes protégées.</summary>
    public static CallerIdentity Caller(this HttpContext http) =>
        http.Items[nameof(CallerIdentity)] as CallerIdentity
        ?? throw new InvalidOperationException("Route protégée appelée sans identité : vérifier CallerIdentityMiddleware.");

    internal static void SetCaller(this HttpContext http, CallerIdentity caller) => http.Items[nameof(CallerIdentity)] = caller;
}
