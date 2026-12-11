using Eap.Core.FinOps;

namespace Eap.Api.Contracts;

/// <summary>Consommation d'une journée, par agent et par modèle (<c>GET /finops/usage</c>).</summary>
/// <param name="Scope"><see cref="CurrentUser"/> (l'utilisateur connecté) ou <see cref="AllUsers"/> (administrateurs).</param>
public sealed record UsageReport(DateOnly Day, string Scope, decimal TotalUsd, IReadOnlyList<UsageSummary> Lines)
{
    public const string CurrentUser = "me";
    public const string AllUsers = "all";

    public static UsageReport From(DateOnly day, string scope, IReadOnlyList<UsageSummary> lines) =>
        new(day, scope, lines.Sum(l => l.CostUsd), lines);
}
