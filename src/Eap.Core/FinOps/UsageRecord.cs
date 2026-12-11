namespace Eap.Core.FinOps;

/// <summary>Une ligne de consommation : un appel de modèle, rattaché à un agent et à un utilisateur.</summary>
public sealed record UsageRecord(
    DateTimeOffset Timestamp,
    string TraceId,
    string AgentId,
    string AgentVersion,
    string UserId,
    string Provider,
    string Model,
    string ServedModel,
    long InputTokens,
    long OutputTokens,
    decimal CostUsd,
    bool CostEstimated,
    double LatencyMs);
