using System.Diagnostics;
using Eap.Core.FinOps;
using Eap.Core.Guardrails;
using Eap.Core.Knowledge;
using Eap.Core.Models;
using Microsoft.Extensions.AI;

namespace Eap.Core.Agents;

/// <summary>
/// Exécute un tour de conversation : garde-fous FinOps → récupération du contexte →
/// appel du modèle → enregistrement de la consommation et traçabilité.
/// </summary>
public sealed class AgentRunner(
    ChatClientFactory clients,
    IUsageLedger ledger,
    Func<AgentManifest, IKnowledgeRetriever> knowledgeFor,
    TimeProvider? time = null,
    ModelOverride? modelOverride = null)
{
    public static readonly ActivitySource Activity = new("Eap.Agents");
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IKnowledgeRetriever, KnownSources> _knownSources = new();
    // Comptes plafonnés en tokens : une question à la fois par compte. Sans cela, des questions simultanées passeraient
    // toutes le contrôle avant que la première soit enregistrée. Verrou en mémoire : valable pour une instance unique.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> _cappedUsers = new();

    public Task<AgentReply> AskAsync(AgentManifest agent, string userId, string question, CancellationToken ct = default) =>
        AskAsync(agent, userId, question, dailyTokenLimit: null, ct);

    /// <param name="dailyTokenLimit">Plafond de tokens par jour pour cet utilisateur, tous agents confondus (entrée + sortie).
    /// Null : pas de plafond. Vérifié avant l'appel : la dernière question acceptée peut le dépasser d'une réponse au plus.</param>
    public async Task<AgentReply> AskAsync(AgentManifest agent, string userId, string question, long? dailyTokenLimit, CancellationToken ct = default)
    {
        if (dailyTokenLimit is null)
            return await AskCoreAsync(agent, userId, question, null, ct);

        var gate = _cappedUsers.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            return await AskCoreAsync(agent, userId, question, dailyTokenLimit, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<AgentReply> AskCoreAsync(AgentManifest agent, string userId, string question, long? dailyTokenLimit, CancellationToken ct)
    {
        if (agent.Status == AgentStatus.Retired)
            throw new InvalidOperationException($"L'agent {agent.Id} est retiré du service.");

        var today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);
        // Registre indisponible ici : l'exception remonte et la requête est refusée (dans le doute, on ne dépense pas).
        await EnforceBudgetAsync(agent, userId, dailyTokenLimit, today, ct);

        using var activity = Activity.StartActivity($"agent {agent.Id}");
        activity?.SetTag("eap.agent.id", agent.Id);
        activity?.SetTag("eap.agent.version", agent.Version);
        activity?.SetTag("eap.agent.status", agent.Status.ToString());
        activity?.SetTag("eap.user.id", userId);

        var retriever = knowledgeFor(agent);
        var retrieval = await retriever.SearchAsync(question, ct);
        var chunks = retrieval.Chunks;
        activity?.SetTag("eap.retrieval.mode", retrieval.Mode.ToString());
        activity?.SetTag("eap.retrieval.degraded", retrieval.Degraded);
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, SystemPrompt.Build(agent, chunks)),
            new(ChatRole.User, question),
        };
        var provider = modelOverride?.Provider ?? agent.Model.Provider;
        var model = modelOverride?.Model ?? agent.Model.Name;
        activity?.SetTag("eap.model.provider", provider);

        var options = new ChatOptions
        {
            ModelId = model,
            // Les fournisseurs qui refusent "temperature" (Claude récents) ne la reçoivent pas.
            Temperature = clients.SupportsTemperature(provider) ? agent.Model.Temperature : null,
            MaxOutputTokens = agent.Model.MaxOutputTokens,
        };

        var started = Stopwatch.GetTimestamp();
        ChatResponse response;
        try
        {
            response = await clients.Create(provider, model).GetResponseAsync(messages, options, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Pas le message de l'exception : il peut reprendre le corps d'erreur du fournisseur, et la trace part
            // vers Cloud Trace. Seulement des champs maîtrisés.
            var failure = new ModelProviderException(provider, model, ex);
            activity?.SetStatus(ActivityStatusCode.Error, $"fournisseur {provider} : HTTP {failure.HttpStatus} ({ex.GetType().Name})");
            throw failure;
        }
        var latency = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        // Un alias (ex. "gemini-flash-latest") peut être servi par une autre version : on trace la version réelle.
        var servedModel = string.IsNullOrWhiteSpace(response.ModelId) ? model : response.ModelId;
        activity?.SetTag("eap.model.served", servedModel);

        var inputTokens = response.Usage?.InputTokenCount ?? 0;
        var outputTokens = response.Usage?.OutputTokenCount ?? 0;
        var price = clients.PriceOf(provider, model);
        var cost = price?.Cost(inputTokens, outputTokens) ?? 0m;

        var traceId = activity?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        var usage = new UsageRecord(
            _time.GetUtcNow(), traceId, agent.Id, agent.Version, userId,
            provider, model, servedModel, inputTokens, outputTokens,
            cost, CostEstimated: price is null, latency);
        try
        {
            // Pas le jeton d'annulation de la requête : le modèle a répondu, la consommation doit être comptée
            // même si le client a coupé la connexion entre-temps (sinon les plafonds se contournent).
            await ledger.RecordAsync(usage, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // L'appel au modèle est déjà consommé : l'utilisateur reçoit sa réponse, l'incident est tracé.
            activity?.AddEvent(new ActivityEvent("eap.ledger.error", tags: new ActivityTagsCollection { ["type"] = ex.GetType().Name }));
        }

        activity?.SetTag("eap.cost.usd", (double)cost);
        activity?.SetTag("eap.sources.count", chunks.Count);

        // Réponse coupée par le plafond de tokens : sur les modèles qui raisonnent, le raisonnement interne
        // consomme le même budget que la réponse visible (constaté avec Claude Haiku 5.5 le 2026-11-08).
        var truncated = response.FinishReason == ChatFinishReason.Length;
        activity?.SetTag("eap.response.truncated", truncated);

        // Garde-fous de sortie : appliqués après facturation (l'appel a bien été consommé), avant de répondre.
        var answer = response.Text;
        var actions = new List<GuardrailAction>();
        if (agent.Guardrails.VerifySources && retriever.Corpus.Count > 0)
        {
            var (guarded, action) = SourceGuard.Apply(answer, _knownSources.GetOrAdd(retriever, r => KnownSources.From(r.Corpus)));
            answer = guarded;
            if (action is not null) actions.Add(action);
        }
        activity?.SetTag("eap.guardrail.actions", actions.Count);
        foreach (var a in actions)
            activity?.AddEvent(new ActivityEvent("eap.guardrail", tags: new ActivityTagsCollection { ["rule"] = a.Rule }));

        var sources = chunks.Select(c => $"{c.Source} › {c.Title}").Distinct().ToList();
        return new AgentReply(answer, traceId, sources, usage, truncated, actions,
            ModelAnswer: actions.Count > 0 ? response.Text : null);
    }

    private async Task EnforceBudgetAsync(AgentManifest agent, string userId, long? dailyTokenLimit, DateOnly today, CancellationToken ct)
    {
        if (await ledger.CostTodayAsync(agent.Id, today, ct) >= agent.Budget.DailyUsd)
            throw new QuotaExceededException(
                $"Budget quotidien de l'agent {agent.Id} atteint ({agent.Budget.DailyUsd} USD).");

        if (await ledger.RequestsTodayAsync(agent.Id, userId, today, ct) >= agent.Budget.MaxRequestsPerUserPerDay)
            throw new QuotaExceededException(
                $"Quota atteint : {agent.Budget.MaxRequestsPerUserPerDay} requêtes par jour et par utilisateur.");

        if (dailyTokenLimit is { } limit)
        {
            var used = (await ledger.SummarizeForUserAsync(today, userId, ct)).Sum(s => s.InputTokens + s.OutputTokens);
            if (used >= limit)
                throw new QuotaExceededException(
                    $"Quota du jour atteint : {limit.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))} tokens par jour pour ce compte. Il sera rétabli demain (minuit UTC).");
        }
    }

}
