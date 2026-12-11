namespace Eap.Core.Agents;

/// <summary>Plafond atteint : budget quotidien de l'agent, quota de requêtes ou de tokens de l'utilisateur. La requête est refusée (HTTP 429).</summary>
public sealed class QuotaExceededException(string message) : Exception(message);
