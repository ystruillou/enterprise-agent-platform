using Eap.Core.FinOps;

namespace Eap.Api.Contracts;

/// <summary>Consommation d'une journée, par agent et par modèle (<c>GET /finops/usage</c>).</summary>
public sealed record UsageReport(DateOnly Day, decimal TotalUsd, IReadOnlyList<UsageSummary> Lines)
{
    public static UsageReport From(DateOnly day, IReadOnlyList<UsageSummary> lines) => new(day, lines.Sum(l => l.CostUsd), lines);
}
