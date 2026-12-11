using Eap.Core.Agents;
using Eap.Core.FinOps;

namespace Eap.Api.Contracts;

/// <summary>Question posée à un agent (<c>POST /agents/{id}/chat</c>).</summary>
public sealed record ChatRequest(string Message)
{
    public const int MaxLength = 4000;

    public bool IsValid => !string.IsNullOrWhiteSpace(Message) && Message.Length <= MaxLength;
}

/// <summary>Réponse d'un agent, avec ce qu'elle a coûté et de quoi la retrouver dans les traces.</summary>
public sealed record ChatResponse(string Answer, string TraceId, IReadOnlyList<string> Sources, bool Truncated, ChatUsage Usage)
{
    public static ChatResponse From(AgentReply reply, EuroConversion euro) => new(
        reply.Answer, reply.TraceId, reply.Sources, reply.Truncated,
        new ChatUsage(
            reply.Usage.Provider, reply.Usage.Model, reply.Usage.ServedModel,
            reply.Usage.InputTokens, reply.Usage.OutputTokens,
            euro.ToEur(reply.Usage.CostUsd), reply.Usage.CostUsd, reply.Usage.CostEstimated, Math.Round(reply.Usage.LatencyMs)));
}

/// <param name="ServedModel">Version réellement servie par le fournisseur (un alias peut changer de version).</param>
/// <param name="CostEur">Coût converti au taux configuré (<c>FinOps:UsdToEur</c>).</param>
/// <param name="CostEstimated">Vrai si le tarif du modèle est inconnu de la configuration : coût compté à zéro.</param>
public sealed record ChatUsage(
    string Provider, string Model, string ServedModel,
    long InputTokens, long OutputTokens,
    decimal CostEur, decimal CostUsd, bool CostEstimated, double LatencyMs);
