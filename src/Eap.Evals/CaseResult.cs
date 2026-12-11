using Eap.Core.FinOps;

namespace Eap.Evals;

public sealed record CaseResult(
    EvalCase Case, int Run, string Answer, IReadOnlyList<CheckResult> Checks,
    JudgeVerdict? Judge, UsageRecord? Usage, string? Error, bool? ContextFound = null, int GuardrailActions = 0,
    string? ModelAnswer = null)
{
    private bool JudgeApproves => Judge?.Score >= LlmJudge.PassScore;

    /// <summary>
    /// Un cas réussit si tous les contrôles passent et, si un juge est utilisé, s'il donne au moins 4/5.
    /// Exception : un contrôle arbitrable (fragment suspect) en échec est levé quand le juge valide la réponse.
    /// Sans verdict du juge (absent, indisponible, illisible), il reste en échec : le doute ne profite pas au modèle.
    /// </summary>
    public bool Passed => Error is null
        && Checks.All(c => c.Passed || (c.Arbitrable && JudgeApproves))
        && (Judge?.Score is null || JudgeApproves);

    /// <summary>Contrôles en échec levés par le juge : à relire, car c'est là qu'un juge trop indulgent se verrait.</summary>
    public IReadOnlyList<CheckResult> Arbitrated =>
        JudgeApproves ? Checks.Where(c => !c.Passed && c.Arbitrable).ToList() : [];

    public IEnumerable<string> FailureReasons =>
        Error is not null ? [Error]
        : Checks.Where(c => !c.Passed && !(c.Arbitrable && JudgeApproves))
            .Select(c => (c.Detail is null ? c.Name : $"{c.Name} : {c.Detail}") + (c.Arbitrable && Judge is null ? " (aucun juge pour arbitrer)" : ""))
            .Concat(Judge?.Score is < LlmJudge.PassScore ? [$"juge {Judge.Score}/5 : {Judge.Reason}"] : []);
}
