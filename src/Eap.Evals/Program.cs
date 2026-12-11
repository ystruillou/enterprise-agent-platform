using System.Globalization;
using Eap.Core;
using Eap.Core.Agents;
using Eap.Core.FinOps;
using Eap.Core.Guardrails;
using Eap.Core.Knowledge;
using Eap.Core.Models;
using Eap.Evals;
using Microsoft.Extensions.Configuration;

// Usage :
//   dotnet run --project src/Eap.Evals -- --agent sav-produit
//        [--provider anthropic --model claude-haiku-5-5]   force un modèle (sinon celui de la fiche)
//        [--judge gemini:gemini-3.6-flash]                  ajoute un modèle juge
//        [--retrieval keyword|semantic|hybrid]             force la stratégie de recherche (sinon celle de la fiche)
//        [--no-guardrails]                                  désactive les garde-fous de sortie (mesure du modèle brut)
//        [--retrieval-only]                                 mesure la recherche seule, sans appeler le modèle de chat
//        [--repeat 2] [--delay-ms 1000] [--no-gate] [--report-dir evals/reports]
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var opt = EvalOptions.Parse(args);
var root = RepositoryRoot.Find(AppContext.BaseDirectory, "agents", "evals");

// Même configuration des fournisseurs que l'API, complétée par les variables d'environnement (clés, adresses).
var config = new ConfigurationBuilder()
    .AddJsonFile(Path.Combine(root, "src", "Eap.Api", "appsettings.json"))
    .AddEnvironmentVariables()
    .Build();
var providers = new Dictionary<string, ProviderOptions>(
    config.GetSection("Providers").Get<Dictionary<string, ProviderOptions>>() ?? [], StringComparer.OrdinalIgnoreCase);

// Agent, jeu de test et base de connaissances
var agent = AgentRegistry.LoadFrom(Path.Combine(root, "agents")).Find(opt.Agent)
    ?? throw new ArgumentException($"Agent inconnu : {opt.Agent}");
if (string.IsNullOrWhiteSpace(agent.Evaluation.Dataset))
    throw new InvalidOperationException($"La fiche de {agent.Id} ne déclare pas de jeu d'évaluation.");
if (opt.NoGuardrails) agent.Guardrails.VerifySources = false;
var cases = EvalCase.LoadJsonl(Path.GetFullPath(Path.Combine(agent.BaseDirectory, agent.Evaluation.Dataset)));
var kb = agent.KnowledgeDir is { Length: > 0 } dir ? KnowledgeBase.LoadFrom(Path.Combine(agent.BaseDirectory, dir)) : KnowledgeBase.Empty;

var clients = new ChatClientFactory(providers);
var retrievalMode = opt.Retrieval ?? agent.Retrieval.Mode;
var retriever = new KnowledgeRetrieverFactory(clients, modeOverride: retrievalMode).For(agent);

if (opt.RetrievalOnly)
    return await RetrievalReport.RunAsync(agent, cases, kb, retriever, retrievalMode);

// Campagne : l'agent est exécuté par le même AgentRunner que l'API, avec un registre de consommation en mémoire.
var modelOverride = opt.Provider is null ? null
    : new ModelOverride(opt.Provider, opt.Model ?? throw new ArgumentException("--model est requis avec --provider"));
var runner = new AgentRunner(clients, new InMemoryUsageLedger(), _ => retriever, modelOverride: modelOverride);
var judge = opt.Judge is { } j ? LlmJudge.FromOption(j, clients, kb, agent.SystemPrompt) : null;
var provider = modelOverride?.Provider ?? agent.Model.Provider;
var model = modelOverride?.Model ?? agent.Model.Name;

ConsoleReport.Header(agent.Id, agent.Version, provider, model, retrievalMode.ToString(), agent.Guardrails.VerifySources,
    cases.Count, opt.Repeat, judge?.Label);
var results = await new EvalRunner(runner, agent, KnownSources.From(kb.Chunks), judge, opt.DelayMs)
    .RunAsync(cases, opt.Repeat, ConsoleReport.Case);

var summary = EvalSummary.From(agent, provider, model, judge?.Label,
    retrievalMode.ToString().ToLowerInvariant() + (agent.Guardrails.VerifySources ? "" : "_sans-garde-fou"), results);
var reportPath = ReportWriter.Write(Path.Combine(root, opt.ReportDir), summary);
ConsoleReport.Summary(summary, agent.Evaluation.MinScore, judge is not null, Path.GetRelativePath(root, reportPath));

// Code de sortie non nul sous le seuil : c'est ce qui permet à la CI de bloquer le passage en production.
return summary.MeetsThreshold || opt.NoGate ? 0 : 1;
