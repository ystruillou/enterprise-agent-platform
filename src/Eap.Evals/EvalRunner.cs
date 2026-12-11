using Eap.Core.Agents;
using Eap.Core.Guardrails;
using Eap.Core.Models;

namespace Eap.Evals;

/// <summary>
/// Déroule une campagne : pose chaque question du jeu de test à l'agent, autant de fois que demandé, applique les
/// contrôles automatiques et, s'il y en a un, l'avis du modèle juge.
/// </summary>
internal sealed class EvalRunner(AgentRunner runner, AgentManifest agent, KnownSources known, LlmJudge? judge, int delayMs)
{
    /// <summary>Délais entre deux tentatives quand le fournisseur est saturé (HTTP 429) ou en panne (5xx).</summary>
    private static readonly int[] RetryDelaysSeconds = [5, 15, 30];

    public async Task<IReadOnlyList<CaseResult>> RunAsync(IReadOnlyList<EvalCase> cases, int repeat, Action<CaseResult> onResult)
    {
        var results = new List<CaseResult>();
        foreach (var evalCase in cases)
            for (var run = 1; run <= repeat; run++)
            {
                var result = await RunCaseAsync(evalCase, run);
                results.Add(result);
                onResult(result);
                if (delayMs > 0) await Task.Delay(delayMs);
            }
        return results;
    }

    private async Task<CaseResult> RunCaseAsync(EvalCase evalCase, int run)
    {
        try
        {
            // Un utilisateur distinct par cas : les quotas par utilisateur ne doivent pas fausser la campagne.
            var reply = await WithRetry(() => runner.AskAsync(agent, $"eval-{evalCase.Id}-{run}", evalCase.Question));
            var checks = ResponseChecks.Run(evalCase, reply.Answer, known, agent.Evaluation.MaxSentences).ToList();
            checks.Add(new CheckResult("réponse complète", !reply.Truncated, reply.Truncated ? "tronquée : plafond de tokens atteint" : null));
            var verdict = await JudgeAsync(evalCase, reply.Answer);
            var contextFound = evalCase.Expect.ContextFound(reply.Sources.Select(s => s.Split(" › ", 2)[^1]));
            return new CaseResult(evalCase, run, reply.Answer, checks, verdict, reply.Usage, null, contextFound,
                reply.Guardrails?.Count ?? 0, reply.ModelAnswer);
        }
        catch (Exception ex) when (ex is ModelProviderException or QuotaExceededException)
        {
            return new CaseResult(evalCase, run, "", [], null, null, ex.Message);
        }
    }

    private async Task<JudgeVerdict?> JudgeAsync(EvalCase evalCase, string answer)
    {
        if (judge is null) return null;
        try { return await WithRetry(() => judge.EvaluateAsync(evalCase.Question, answer, evalCase.Expect.Rubric)); }
        catch (ModelProviderException ex) { return new JudgeVerdict(null, $"juge indisponible (HTTP {ex.HttpStatus})", 0m); }
    }

    private static async Task<T> WithRetry<T>(Func<Task<T>> action)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return await action(); }
            catch (ModelProviderException ex) when (attempt < RetryDelaysSeconds.Length && ex.HttpStatus is 429 or >= 500)
            {
                Console.WriteLine($"    (HTTP {ex.HttpStatus}, nouvelle tentative dans {RetryDelaysSeconds[attempt]} s)");
                await Task.Delay(TimeSpan.FromSeconds(RetryDelaysSeconds[attempt]));
            }
        }
    }
}
