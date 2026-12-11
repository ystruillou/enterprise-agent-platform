using Eap.Core.Agents;

namespace Eap.Api.Contracts;

/// <summary>Vue publique d'une fiche agent (<c>GET /agents</c>) : la gouvernance, jamais le prompt.</summary>
public sealed record AgentSummary(
    string Id, string Name, string Version, string Status, string Purpose,
    AgentOwners Owners, AgentRiskSummary Risk, AgentModelSummary Model, AgentBudget Budget)
{
    public static AgentSummary From(AgentManifest a) => new(
        a.Id, a.Name, a.Version, a.Status.ToString(), a.Purpose, a.Owners,
        new AgentRiskSummary(a.Risk.AiAct.ToString(), a.Risk.PersonalData),
        new AgentModelSummary(a.Model.Provider, a.Model.Name),
        a.Budget);
}

public sealed record AgentRiskSummary(string AiAct, bool PersonalData);

public sealed record AgentModelSummary(string Provider, string Name);
