using Eap.Api.FinOps;
using Eap.Core;
using Eap.Core.Agents;
using Eap.Core.FinOps;
using Eap.Core.Knowledge;
using Eap.Core.Models;
using Google.Cloud.Firestore;
using Npgsql;

namespace Eap.Api.Hosting;

/// <summary>Services métier : registre des agents, fournisseurs de modèles, recherche documentaire, exécution, coûts.</summary>
public static class PlatformServices
{
    public static IServiceCollection AddAgentPlatform(this IServiceCollection services, IConfiguration config, string contentRoot)
    {
        // Fiches agents : chemin configuré, sinon dossier « agents » trouvé en remontant l'arborescence.
        var agentsPath = config["Platform:AgentsPath"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(RepositoryRoot.Find(contentRoot, "agents"), "agents");
        services.AddSingleton(AgentRegistry.LoadFrom(agentsPath));

        var providers = config.GetSection("Providers").Get<Dictionary<string, ProviderOptions>>()
            ?? throw new InvalidOperationException("Section 'Providers' absente de la configuration.");
        services.AddSingleton(new ChatClientFactory(new Dictionary<string, ProviderOptions>(providers, StringComparer.OrdinalIgnoreCase)));
        services.AddSingleton(TimeProvider.System);

        // Embeddings : "fake" en développement (sans clé), sinon le fournisseur déclaré dans chaque fiche.
        var embeddingOverride = config["Platform:EmbeddingProviderOverride"] is { Length: > 0 } e ? e : null;
        // Stratégie de recherche imposée à tous les agents. « Keyword » : aucun service d'embeddings nécessaire
        // (serveur sans clé Google, modèle hébergé en privé).
        RetrievalMode? retrievalOverride = config["Platform:RetrievalModeOverride"] is { Length: > 0 } r
            ? Enum.Parse<RetrievalMode>(r, ignoreCase: true)
            : null;
        services.AddSingleton(sp => new KnowledgeRetrieverFactory(sp.GetRequiredService<ChatClientFactory>(), embeddingOverride, retrievalOverride));

        // Fournisseur forcé pour tous les agents (développement, démonstration, comparaison de modèles).
        var modelOverride = config["Platform:ProviderOverride"] is { Length: > 0 } forced
            ? new ModelOverride(forced, config["Platform:ModelOverride"] is { Length: > 0 } m ? m : "fake-model")
            : null;
        services.AddSingleton(sp => new AgentRunner(
            sp.GetRequiredService<ChatClientFactory>(),
            sp.GetRequiredService<IUsageLedger>(),
            sp.GetRequiredService<KnowledgeRetrieverFactory>().For,
            sp.GetRequiredService<TimeProvider>(),
            modelOverride));
        return services;
    }

    /// <summary>
    /// Registre de consommation (plafonds et tableau des coûts) : en mémoire par défaut (développement, tests) ;
    /// Firestore sur Google Cloud ; PostgreSQL sur un serveur classique. Les deux derniers survivent aux redémarrages.
    /// Enregistre aussi la conversion des coûts en euros et, s'il est configuré, sa mise à jour quotidienne.
    /// </summary>
    public static IServiceCollection AddUsageLedger(this IServiceCollection services, IConfiguration config)
    {
        // Affichage en euros : taux de référence BCE (valeur d'un dollar), daté. Les montants restent stockés en USD.
        // Taux de départ lu dans la configuration ; mis à jour chaque jour depuis la BCE si FinOps:UsdToEurSource est renseigné.
        var rate = config.GetValue<decimal?>("FinOps:UsdToEur")
            ?? throw new InvalidOperationException("FinOps:UsdToEur est obligatoire (valeur d'un dollar en euros).");
        DateOnly? rateDate = config["FinOps:UsdToEurDate"] is { Length: > 0 } rd ? DateOnly.Parse(rd, System.Globalization.CultureInfo.InvariantCulture) : null;
        services.AddSingleton(new EuroRateProvider(EuroConversion.Create(rate, rateDate)));
        if (config["FinOps:UsdToEurSource"] is { Length: > 0 } source)
        {
            services.AddHttpClient(nameof(EuroRateUpdater), c => c.Timeout = TimeSpan.FromSeconds(30));
            services.AddHostedService(sp => new EuroRateUpdater(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(EuroRateUpdater)),
                sp.GetRequiredService<EuroRateProvider>(), new Uri(source),
                sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<EuroRateUpdater>>()));
        }

        var kind = config["FinOps:Ledger"] is { Length: > 0 } k ? k : "InMemory";
        switch (kind.ToLowerInvariant())
        {
            case "inmemory":
                services.AddSingleton<IUsageLedger, InMemoryUsageLedger>();
                break;

            case "firestore":
                var project = config["Gcp:ProjectId"];
                if (string.IsNullOrWhiteSpace(project))
                    throw new InvalidOperationException("Gcp:ProjectId est obligatoire avec FinOps:Ledger = Firestore.");
                var firestore = new FirestoreDbBuilder
                {
                    ProjectId = project,
                    DatabaseId = config["FinOps:FirestoreDatabase"] is { Length: > 0 } dbId ? dbId : "(default)",
                    EmulatorDetection = Google.Api.Gax.EmulatorDetection.EmulatorOrProduction, // émulateur si FIRESTORE_EMULATOR_HOST
                }.Build();
                services.AddSingleton<IUsageLedger>(new FirestoreUsageLedger(firestore));
                break;

            case "postgres":
                // Chaîne de connexion fournie par l'environnement (ConnectionStrings__Eap), jamais dans le dépôt.
                var connection = config.GetConnectionString("Eap");
                if (string.IsNullOrWhiteSpace(connection))
                    throw new InvalidOperationException("ConnectionStrings:Eap est obligatoire avec FinOps:Ledger = Postgres.");
                var ledger = new PostgresUsageLedger(NpgsqlDataSource.Create(connection));
                services.AddSingleton(ledger);
                services.AddSingleton<IUsageLedger>(ledger);
                services.AddHostedService<PostgresSchemaInitializer>();
                break;

            default:
                throw new InvalidOperationException($"FinOps:Ledger inconnu : {kind} (InMemory, Firestore ou Postgres).");
        }
        return services;
    }
}

/// <summary>Crée la table de consommation au démarrage, avant la première requête.</summary>
internal sealed class PostgresSchemaInitializer(PostgresUsageLedger ledger) : IHostedService
{
    public Task StartAsync(CancellationToken ct) => ledger.EnsureSchemaAsync(ct);
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
