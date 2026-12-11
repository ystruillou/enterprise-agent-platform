using Eap.Core.FinOps;
using Eap.Core.Guardrails;

namespace Eap.Core.Agents;

/// <summary>Réponse d'un agent : texte, sources, consommation et interventions des garde-fous.</summary>
public sealed record AgentReply(
    string Answer,
    string TraceId,
    IReadOnlyList<string> Sources,
    UsageRecord Usage,
    bool Truncated = false,
    IReadOnlyList<GuardrailAction>? Guardrails = null,
    string? ModelAnswer = null);
// ModelAnswer : réponse du modèle AVANT garde-fous, renseignée seulement s'ils l'ont modifiée.
// Sert à l'évaluation (vérifier que le garde-fou ne corrige pas à tort) ; l'API ne l'expose pas.
