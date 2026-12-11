using System.Collections.Concurrent;

namespace Eap.Core.FinOps;

/// <summary>Registre en mémoire : développement, tests et évaluations. Remis à zéro à chaque redémarrage.</summary>
public sealed class InMemoryUsageLedger : IUsageLedger
{
    private readonly ConcurrentQueue<UsageRecord> _records = new();

    public Task RecordAsync(UsageRecord record, CancellationToken ct = default)
    {
        _records.Enqueue(record);
        return Task.CompletedTask;
    }

    public Task<decimal> CostTodayAsync(string agentId, DateOnly day, CancellationToken ct = default) =>
        Task.FromResult(OfDay(day).Where(r => r.AgentId == agentId).Sum(r => r.CostUsd));

    public Task<int> RequestsTodayAsync(string agentId, string userId, DateOnly day, CancellationToken ct = default) =>
        Task.FromResult(OfDay(day).Count(r => r.AgentId == agentId && r.UserId == userId));

    public Task<IReadOnlyList<UsageSummary>> SummarizeAsync(DateOnly day, CancellationToken ct = default) =>
        Task.FromResult(Summarize(OfDay(day)));

    public Task<IReadOnlyList<UsageSummary>> SummarizeForUserAsync(DateOnly day, string userId, CancellationToken ct = default) =>
        Task.FromResult(Summarize(OfDay(day).Where(r => r.UserId == userId)));

    private static IReadOnlyList<UsageSummary> Summarize(IEnumerable<UsageRecord> records) => records
        .GroupBy(r => (r.AgentId, r.Provider, r.Model))
        .Select(g => new UsageSummary(
            g.Key.AgentId, g.Key.Provider, g.Key.Model, g.Count(),
            g.Sum(r => r.InputTokens), g.Sum(r => r.OutputTokens), g.Sum(r => r.CostUsd)))
        .OrderByDescending(s => s.CostUsd)
        .ToList();

    private IEnumerable<UsageRecord> OfDay(DateOnly day) =>
        _records.Where(r => DateOnly.FromDateTime(r.Timestamp.UtcDateTime) == day);
}
