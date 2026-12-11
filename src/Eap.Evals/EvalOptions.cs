using Eap.Core.Knowledge;

namespace Eap.Evals;

/// <summary>Options de la ligne de commande (voir l'usage en tête de Program.cs).</summary>
internal sealed record EvalOptions(string Agent, string? Provider, string? Model, string? Judge, int Repeat, int DelayMs, bool NoGate, string ReportDir,
    RetrievalMode? Retrieval, bool RetrievalOnly, bool NoGuardrails)
{
    public static EvalOptions Parse(string[] args)
    {
        string? Get(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        return new EvalOptions(
            Get("--agent") ?? throw new ArgumentException("--agent est obligatoire"),
            Get("--provider"), Get("--model"), Get("--judge"),
            int.TryParse(Get("--repeat"), out var r) && r > 0 ? r : 1,
            int.TryParse(Get("--delay-ms"), out var d) && d >= 0 ? d : 1000,
            args.Contains("--no-gate"),
            Get("--report-dir") ?? Path.Combine("evals", "reports"),
            Get("--retrieval") is { } m ? Enum.Parse<RetrievalMode>(m, ignoreCase: true) : null,
            args.Contains("--retrieval-only"),
            args.Contains("--no-guardrails"));
    }
}
