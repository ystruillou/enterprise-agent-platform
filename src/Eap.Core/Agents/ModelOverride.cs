namespace Eap.Core.Agents;

/// <summary>Force un fournisseur/modèle pour tous les agents (dev, CI, démo sans clé).</summary>
public sealed record ModelOverride(string Provider, string Model);
