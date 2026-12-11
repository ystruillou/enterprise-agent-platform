namespace Eap.Api.Contracts;

/// <summary>Connexion en mode Local (<c>POST /auth/login</c>).</summary>
public sealed record LoginRequest(string? UserId, string? Password);

/// <summary>L'utilisateur connecté (<c>GET /me</c>). L'adresse e-mail n'est renvoyée qu'à son titulaire.</summary>
/// <param name="DailyTokenLimit">Plafond de tokens par jour du compte ; null : pas de plafond.</param>
public sealed record MeResponse(string UserId, string? Email, string AuthMode, bool IsAdmin, long? DailyTokenLimit);
