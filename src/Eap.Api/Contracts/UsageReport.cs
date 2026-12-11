using Eap.Core.FinOps;

namespace Eap.Api.Contracts;

/// <summary>Consommation d'une journée, par agent et par modèle (<c>GET /finops/usage</c>), en euros et en dollars.</summary>
/// <param name="Scope"><see cref="CurrentUser"/> (l'utilisateur connecté) ou <see cref="AllUsers"/> (administrateurs).</param>
/// <param name="UsdToEur">Taux appliqué : valeur d'un dollar en euros, à la date <paramref name="RateDate"/>.</param>
public sealed record UsageReport(
    DateOnly Day, string Scope, decimal TotalEur, decimal TotalUsd, decimal UsdToEur, DateOnly? RateDate,
    IReadOnlyList<UsageLine> Lines)
{
    public const string CurrentUser = "me";
    public const string AllUsers = "all";

    public static UsageReport From(DateOnly day, string scope, IReadOnlyList<UsageSummary> summaries, EuroConversion euro)
    {
        var lines = summaries.Select(s => UsageLine.From(s, euro)).ToList();
        var totalUsd = summaries.Sum(s => s.CostUsd);
        return new(day, scope, euro.ToEur(totalUsd), totalUsd, euro.UsdToEur, euro.RateDate, lines);
    }
}

/// <summary>Une ligne du tableau des coûts : un agent, un modèle.</summary>
public sealed record UsageLine(
    string AgentId, string Provider, string Model, int Requests, long InputTokens, long OutputTokens,
    decimal CostEur, decimal CostUsd)
{
    public static UsageLine From(UsageSummary s, EuroConversion euro) => new(
        s.AgentId, s.Provider, s.Model, s.Requests, s.InputTokens, s.OutputTokens, euro.ToEur(s.CostUsd), s.CostUsd);
}
