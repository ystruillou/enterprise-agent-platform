namespace Eap.Core.Guardrails;

/// <summary>Intervention d'un garde-fou sur une réponse, tracée et remontée à l'appelant.</summary>
public sealed record GuardrailAction(string Rule, string Detail);
