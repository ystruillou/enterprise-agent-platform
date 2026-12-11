namespace Eap.Core.Models;

/// <summary>
/// Configuration d'un fournisseur de modèles. Gemini, Claude, OpenAI et Qwen exposent tous
/// une API compatible OpenAI : un seul client suffit pour démarrer, on changera pour les SDK
/// natifs quand on aura besoin de fonctions propres à un fournisseur.
/// </summary>
public sealed class ProviderOptions
{
    /// <summary>URL de base compatible OpenAI. Vide pour le fournisseur "fake".</summary>
    public string? Endpoint { get; set; }

    /// <summary>
    /// Nom d'une variable d'environnement qui contient l'adresse du serveur (serveur privé, dont l'adresse
    /// ne doit pas figurer dans le dépôt). <see cref="Endpoint"/> est alors un chemin relatif à cette adresse (ex. "v1/").
    /// </summary>
    public string? EndpointEnv { get; set; }

    /// <summary>Nom de la variable d'environnement qui contient la clé (jamais la clé elle-même).</summary>
    public string? ApiKeyEnv { get; set; }

    /// <summary>
    /// Le fournisseur accepte-t-il le paramètre <c>temperature</c> ? Les modèles Claude récents le refusent (HTTP 400).
    /// </summary>
    public bool SupportsTemperature { get; set; } = true;

    /// <summary>Tarifs par modèle, en USD par million de tokens.</summary>
    public Dictionary<string, ModelPrice> Prices { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record ModelPrice
{
    public decimal InputPerMillion { get; init; }
    public decimal OutputPerMillion { get; init; }

    public decimal Cost(long inputTokens, long outputTokens) =>
        (inputTokens * InputPerMillion + outputTokens * OutputPerMillion) / 1_000_000m;
}
