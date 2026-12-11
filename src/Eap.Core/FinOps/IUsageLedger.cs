namespace Eap.Core.FinOps;

/// <summary>
/// Registre de consommation : sert aux plafonds (budget par agent, quota par utilisateur) et au tableau FinOps.
/// En mémoire en développement et en évaluation ; persistant en production (Firestore), pour que les plafonds
/// survivent aux redémarrages et soient partagés entre instances.
/// </summary>
public interface IUsageLedger
{
    Task RecordAsync(UsageRecord record, CancellationToken ct = default);
    Task<decimal> CostTodayAsync(string agentId, DateOnly day, CancellationToken ct = default);
    Task<int> RequestsTodayAsync(string agentId, string userId, DateOnly day, CancellationToken ct = default);
    /// <summary>Consommation de la journée, tous utilisateurs confondus, par agent et par modèle.</summary>
    Task<IReadOnlyList<UsageSummary>> SummarizeAsync(DateOnly day, CancellationToken ct = default);
    /// <summary>Consommation de la journée d'un seul utilisateur, par agent et par modèle.</summary>
    Task<IReadOnlyList<UsageSummary>> SummarizeForUserAsync(DateOnly day, string userId, CancellationToken ct = default);
}
