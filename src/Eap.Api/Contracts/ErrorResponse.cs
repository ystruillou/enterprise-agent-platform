namespace Eap.Api.Contracts;

/// <summary>Corps de toute réponse d'erreur : un message pour l'utilisateur, sans détail technique.</summary>
public sealed record ErrorResponse(string Error);
