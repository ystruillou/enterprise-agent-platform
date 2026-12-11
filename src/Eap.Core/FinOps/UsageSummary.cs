namespace Eap.Core.FinOps;

/// <summary>Consommation agrégée d'une journée pour un agent et un modèle.</summary>
public sealed record UsageSummary(
    string AgentId,
    string Provider,
    string Model,
    int Requests,
    long InputTokens,
    long OutputTokens,
    decimal CostUsd);
