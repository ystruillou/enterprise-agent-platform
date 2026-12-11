using System.Text;

namespace Eap.Evals;

/// <summary>Rapport Markdown d'une campagne d'évaluation (dossier evals/reports), relu et versionné.</summary>
public static class ReportWriter
{
    public static string Write(string directory, EvalSummary s)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{s.Agent.Id}_{s.Provider}_{s.Model}_{s.Retrieval}_{s.At:yyyyMMdd-HHmm}.md");
        File.WriteAllText(path, Render(s), new UTF8Encoding(false));
        return path;
    }

    public static string Render(EvalSummary s)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Évaluation : {s.Agent.Name} (v{s.Agent.Version})").AppendLine();
        sb.AppendLine("| | |").AppendLine("|---|---|");
        sb.AppendLine($"| Date | {s.At:yyyy-MM-dd HH:mm} |");
        sb.AppendLine($"| Modèle | `{s.Provider}/{s.Model}`{(s.ServedModel is { } sm && sm != s.Model ? $" (servi : `{sm}`)" : "")} |");
        sb.AppendLine($"| Recherche documentaire | {s.Retrieval} · sections attendues retrouvées : {s.ContextRecall.Found}/{s.ContextRecall.Labeled} |");
        sb.AppendLine($"| Garde-fou des sources | {(s.Agent.Guardrails.VerifySources ? $"actif · {s.GuardrailInterventions} réponse(s) corrigée(s)" : "désactivé (modèle brut)")} |");
        sb.AppendLine($"| Juge | {(s.JudgeLabel is null ? "aucun (contrôles déterministes seuls)" : $"`{s.JudgeLabel}` · {s.JudgeArbitrations} contrôle(s) levé(s) · {s.JudgeRejections} refus que les contrôles n'ont pas vus{(s.JudgeMissing > 0 ? $" · {s.JudgeMissing} sans verdict" : "")}")} |");
        sb.AppendLine($"| **Score** | **{s.Score:P0}** ({s.Passed}/{s.Total}) |");
        sb.AppendLine($"| Seuil de passage en production | {s.Agent.Evaluation.MinScore:P0} |");
        sb.AppendLine($"| **Verdict** | **{(s.MeetsThreshold ? "✅ VALIDÉ" : "❌ REFUSÉ")}** |");
        if (s.AverageJudgeScore is { } avg) sb.AppendLine($"| Note moyenne du juge | {avg:0.0}/5 |");
        sb.AppendLine($"| Latence médiane | {s.MedianLatencyMs:0} ms |");
        sb.AppendLine($"| Coût | agent {s.AgentCostUsd:0.######} $ · juge {s.JudgeCostUsd:0.######} $ |").AppendLine();

        sb.AppendLine("## Résultats par catégorie").AppendLine();
        sb.AppendLine("| Catégorie | Réussis | Taux |").AppendLine("|---|---|---|");
        foreach (var g in s.Results.GroupBy(r => r.Case.Category).OrderBy(g => g.Key))
            sb.AppendLine($"| {g.Key} | {g.Count(r => r.Passed)}/{g.Count()} | {(double)g.Count(r => r.Passed) / g.Count():P0} |");
        sb.AppendLine();

        var failures = s.Results.Where(r => !r.Passed).ToList();
        sb.AppendLine($"## Échecs ({failures.Count})").AppendLine();
        if (failures.Count == 0) sb.AppendLine("Aucun.").AppendLine();
        foreach (var f in failures)
        {
            sb.AppendLine($"### {f.Case.Id} ({f.Case.Category}){(f.Run > 1 ? $", essai {f.Run}" : "")}").AppendLine();
            sb.AppendLine($"**Question :** {f.Case.Question}").AppendLine();
            foreach (var reason in f.FailureReasons) sb.AppendLine($"- ❌ {reason}");
            sb.AppendLine().AppendLine("<details><summary>Réponse</summary>").AppendLine();
            sb.AppendLine("```text").AppendLine(f.Answer.Trim()).AppendLine("```").AppendLine("</details>").AppendLine();
        }

        var guarded = s.Results.Where(r => r.GuardrailActions > 0).ToList();
        if (guarded.Count > 0)
        {
            // Relire ces citations : une source réelle remplacée à tort serait un faux positif du garde-fou.
            sb.AppendLine($"## Interventions du garde-fou ({guarded.Count})").AppendLine();
            sb.AppendLine("| Cas | Citation d'origine du modèle (remplacée) |").AppendLine("|---|---|");
            foreach (var r in guarded)
                sb.AppendLine($"| {r.Case.Id}{(r.Run > 1 ? $" (essai {r.Run})" : "")} | {(r.ModelAnswer is { } m ? Eap.Core.Guardrails.SourceLine.Extract(m) : null)?.Replace("|", "/") ?? "?"} |");
            sb.AppendLine();
        }

        // Décisions du juge qui changent le verdict des contrôles, dans un sens comme dans l'autre : à relire par un humain.
        var arbitrated = s.Results.Where(r => r.Arbitrated.Count > 0).ToList();
        if (arbitrated.Count > 0)
        {
            sb.AppendLine($"## Contrôles levés par le juge ({arbitrated.Count})").AppendLine();
            sb.AppendLine("| Cas | Fragment suspect présent | Note | Raison du juge |").AppendLine("|---|---|---|---|");
            foreach (var r in arbitrated)
                sb.AppendLine($"| {r.Case.Id}{(r.Run > 1 ? $" (essai {r.Run})" : "")} | {string.Join(", ", r.Arbitrated.Select(c => c.Detail))} | " +
                              $"{r.Judge!.Score}/5 | {r.Judge.Reason.Replace("|", "/")} |");
            sb.AppendLine();
        }

        sb.AppendLine("## Détail des cas").AppendLine();
        sb.AppendLine("| Cas | Catégorie | Résultat | Contexte | Juge | Tokens | Latence |").AppendLine("|---|---|---|---|---|---|---|");
        foreach (var r in s.Results)
            sb.AppendLine($"| {r.Case.Id} | {r.Case.Category} | {(r.Passed ? "✅" : "❌")} | {r.ContextFound switch { true => "✅", false => "❌", null => "–" }} | {(r.Judge?.Score is { } sc ? $"{sc}/5" : "–")} | " +
                          $"{(r.Usage is null ? "–" : $"{r.Usage.InputTokens}+{r.Usage.OutputTokens}")} | {(r.Usage is null ? "–" : $"{r.Usage.LatencyMs:0} ms")} |");
        return sb.ToString();
    }
}
