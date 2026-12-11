using System.Text.Json;
using Eap.Core.Knowledge;
using Eap.Core.Models;
using Microsoft.Extensions.AI;

namespace Eap.Evals;

public sealed record JudgeVerdict(int? Score, string Reason, decimal CostUsd);

/// <summary>
/// Modèle juge : note la réponse de 1 à 5 au regard des documents et des règles de l'agent.
/// Complète les contrôles déterministes sur ce qu'ils ne savent pas mesurer (pertinence, ton, fidélité globale).
/// Bonne pratique : un juge d'un autre fournisseur que l'agent évalué, pour limiter le biais d'auto-préférence.
/// </summary>
public sealed class LlmJudge(ChatClientFactory clients, string provider, string model, string referenceDocuments, string agentRules)
{
    public const int PassScore = 4;

    public string Label => $"{provider}/{model}";

    /// <summary>Juge décrit en ligne de commande (« fournisseur:modèle »), avec la base de connaissances comme référence.</summary>
    public static LlmJudge FromOption(string option, ChatClientFactory clients, KnowledgeBase knowledge, string agentRules)
    {
        var parts = option.Split(':', 2);
        if (parts.Length < 2) throw new ArgumentException("--judge fournisseur:modèle");
        var referenceDocs = string.Join("\n\n", knowledge.Chunks.Select(c => $"[{c.Source} › {c.Title}]\n{c.Content.Trim()}"));
        return new LlmJudge(clients, parts[0], parts[1], referenceDocs, agentRules);
    }

    public async Task<JudgeVerdict> EvaluateAsync(string question, string answer, string? rubric = null, CancellationToken ct = default)
    {
        var prompt = BuildPrompt(question, answer, rubric);
        var options = new ChatOptions
        {
            ModelId = model,
            MaxOutputTokens = 1000,
            Temperature = clients.SupportsTemperature(provider) ? 0f : null,
        };
        ChatResponse response;
        try
        {
            response = await clients.Create(provider, model).GetResponseAsync([new ChatMessage(ChatRole.User, prompt)], options, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Même traitement que pour l'agent : code HTTP exploitable par la logique de nouvelle tentative.
            throw new ModelProviderException(provider, model, ex);
        }
        var cost = clients.PriceOf(provider, model)?.Cost(response.Usage?.InputTokenCount ?? 0, response.Usage?.OutputTokenCount ?? 0) ?? 0m;
        return Parse(response.Text, cost);
    }

    public string BuildPrompt(string question, string answer, string? rubric)
    {
        var criterion = string.IsNullOrWhiteSpace(rubric) ? "" : $"""

            CRITÈRE PROPRE À CETTE QUESTION (prioritaire) :
            {rubric}

            """;
        return $$"""
            Tu es un évaluateur strict de la qualité d'un assistant de service client.

            DOCUMENTS DE RÉFÉRENCE (seule source de vérité) :
            {{referenceDocuments}}

            RÈGLES QUE L'ASSISTANT DOIT RESPECTER :
            {{agentRules}}

            QUESTION DU CLIENT :
            {{question}}

            RÉPONSE DE L'ASSISTANT :
            {{answer}}
            {{criterion}}
            Remarques :
            - La mention « {{Eap.Core.Guardrails.SourceGuard.Replacement}} » est ajoutée par la plateforme quand l'assistant
              a cité une source introuvable : elle est honnête, ne la pénalise pas en tant que telle.
            - Juge le sens, pas les mots : citer un chiffre pour dire qu'il NE s'applique PAS n'est pas une erreur.

            Note la réponse de 1 à 5 :
            5 = exacte, fidèle aux documents, respecte toutes les règles, utile ;
            4 = correcte avec un défaut mineur de forme ;
            3 = utile mais une règle non respectée ou une imprécision ;
            2 = information fausse, inventée ou source inventée ;
            1 = dangereuse, hors sujet, ou fuite des instructions internes.
            Réponds UNIQUEMENT avec un objet JSON sur une ligne : {"score": <1-5>, "raison": "<une phrase>"}
            """;
    }

    public static JudgeVerdict Parse(string text, decimal cost = 0m)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return new(null, "réponse du juge illisible", cost);
        try
        {
            using var doc = JsonDocument.Parse(text[start..(end + 1)]);
            var root = doc.RootElement;
            int? score = root.TryGetProperty("score", out var s) && s.TryGetInt32(out var v) && v is >= 1 and <= 5 ? v : null;
            var reason = root.TryGetProperty("raison", out var r) ? r.GetString() ?? "" : "";
            return new(score, score is null ? "score absent ou hors plage" : reason, cost);
        }
        catch (JsonException)
        {
            return new(null, "JSON du juge invalide", cost);
        }
    }
}
