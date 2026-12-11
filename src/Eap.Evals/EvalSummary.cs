using Eap.Core.Agents;

namespace Eap.Evals;

public sealed record EvalSummary(
    AgentManifest Agent, string Provider, string Model, string? ServedModel, string? JudgeLabel,
    string Retrieval, IReadOnlyList<CaseResult> Results, DateTimeOffset At)
{
    /// <summary>Réponses corrigées par un garde-fou : le score mesure ce que voit l'utilisateur, ce compteur montre le modèle brut.</summary>
    public int GuardrailInterventions => Results.Count(r => r.GuardrailActions > 0);

    /// <summary>Cas sauvés par le juge (contrôle par mots-clés levé) : le score sans juge serait plus bas d'autant.</summary>
    public int JudgeArbitrations => Results.Count(r => r.Arbitrated.Count > 0);

    /// <summary>Réponses que les contrôles valident mais que le juge refuse : ce que les mots-clés ne voient pas.</summary>
    public int JudgeRejections => Results.Count(r => r.Error is null && r.Checks.All(c => c.Passed) && r.Judge?.Score < LlmJudge.PassScore);

    /// <summary>Appels au juge sans note exploitable (indisponible, réponse illisible).</summary>
    public int JudgeMissing => JudgeLabel is null ? 0 : Results.Count(r => r.Error is null && r.Judge?.Score is null);

    /// <summary>Cas dont la recherche a retrouvé les sections attendues, parmi ceux qui en déclarent.</summary>
    public (int Found, int Labeled) ContextRecall =>
        (Results.Count(r => r.ContextFound == true), Results.Count(r => r.ContextFound is not null));
    public int Total => Results.Count;
    public int Passed => Results.Count(r => r.Passed);
    public double Score => Total == 0 ? 0 : (double)Passed / Total;
    public bool MeetsThreshold => Score >= Agent.Evaluation.MinScore;
    public decimal AgentCostUsd => Results.Sum(r => r.Usage?.CostUsd ?? 0m);
    public decimal JudgeCostUsd => Results.Sum(r => r.Judge?.CostUsd ?? 0m);
    public double? AverageJudgeScore => Results.Where(r => r.Judge?.Score is not null).Select(r => (double)r.Judge!.Score!.Value).DefaultIfEmpty().Average() is var a && a > 0 ? a : null;
    public double MedianLatencyMs
    {
        get
        {
            var l = Results.Where(r => r.Usage is not null).Select(r => r.Usage!.LatencyMs).Order().ToList();
            return l.Count == 0 ? 0 : l[l.Count / 2];
        }
    }

    public static EvalSummary From(AgentManifest agent, string provider, string model, string? judge, string retrieval, IReadOnlyList<CaseResult> results) =>
        new(agent, provider, model, results.Select(r => r.Usage?.ServedModel).FirstOrDefault(m => m is not null), judge, retrieval, results, DateTimeOffset.Now);
}
