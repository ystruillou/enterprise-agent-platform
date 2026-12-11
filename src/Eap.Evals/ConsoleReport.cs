namespace Eap.Evals;

/// <summary>Affichage de la campagne dans le terminal : une ligne par cas, puis le bilan.</summary>
internal static class ConsoleReport
{
    public static void Header(string agentId, string version, string provider, string model, string retrieval,
        bool guardrails, int cases, int repeat, string? judge) =>
        Console.WriteLine($"Évaluation de {agentId} v{version} sur {provider}/{model}, recherche {retrieval}, " +
                          $"garde-fous {(guardrails ? "actifs" : "désactivés")} : {cases} cas × {repeat}" +
                          (judge is null ? "" : $", juge {judge}"));

    public static void Case(CaseResult r) =>
        Console.WriteLine($"  {(r.Passed ? "OK  " : "ÉCHEC")} {r.Case.Id,-8} {r.Case.Category,-15} " +
                          (r.ContextFound == false ? "[contexte manquant] " : "") +
                          (r.GuardrailActions > 0 ? "[garde-fou] " : "") +
                          (r.Arbitrated.Count > 0 ? "[levé par le juge] " : "") +
                          (r.Judge?.Score is { } js ? $"[juge {js}/5] " : "") +
                          (r.Passed ? "" : string.Join(" ; ", r.FailureReasons)));

    public static void Summary(EvalSummary s, double minScore, bool withJudge, string reportPath)
    {
        Console.WriteLine();
        Console.WriteLine($"Score : {s.Score:P0} ({s.Passed}/{s.Total})  seuil : {minScore:P0}  →  " + (s.MeetsThreshold ? "VALIDÉ" : "REFUSÉ"));
        Console.WriteLine($"Garde-fou : {s.GuardrailInterventions} réponse(s) corrigée(s) (sources inventées par le modèle)");
        if (withJudge)
            Console.WriteLine($"Juge : {s.JudgeArbitrations} contrôle(s) levé(s), {s.JudgeRejections} refus non vus par les contrôles, " +
                              $"{s.JudgeMissing} sans verdict, note moyenne {s.AverageJudgeScore:0.0}/5");
        Console.WriteLine($"Recherche : sections attendues retrouvées {s.ContextRecall.Found}/{s.ContextRecall.Labeled}");
        Console.WriteLine($"Coût : agent {s.AgentCostUsd:0.######} $, juge {s.JudgeCostUsd:0.######} $ · latence médiane {s.MedianLatencyMs:0} ms");
        Console.WriteLine($"Rapport : {reportPath}");
    }
}
