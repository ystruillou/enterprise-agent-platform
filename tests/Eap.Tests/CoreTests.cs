using Eap.Core;
using Eap.Core.Agents;
using Eap.Core.FinOps;
using Eap.Core.Knowledge;
using Eap.Core.Models;

namespace Eap.Tests;

public class CoreTests
{
    internal static readonly string AgentsRoot = Path.Combine(RepositoryRoot.Find(AppContext.BaseDirectory, "agents"), "agents");


    private static (AgentRunner Runner, InMemoryUsageLedger Ledger, AgentManifest Sav) CreateRunner()
    {
        var registry = AgentRegistry.LoadFrom(AgentsRoot);
        var sav = registry.Find("sav-produit")!;
        var providers = new Dictionary<string, ProviderOptions>
        {
            ["fake"] = new() { Prices = { ["fake-model"] = new ModelPrice { InputPerMillion = 1m, OutputPerMillion = 2m } } },
        };
        var ledger = new InMemoryUsageLedger();
        var kb = KnowledgeBase.LoadFrom(Path.Combine(sav.BaseDirectory, sav.KnowledgeDir!));
        var runner = new AgentRunner(new ChatClientFactory(providers), ledger, _ => kb,
            modelOverride: new ModelOverride("fake", "fake-model"));
        return (runner, ledger, sav);
    }

    [Fact]
    public void Registry_loads_all_sample_agents()
    {
        var registry = AgentRegistry.LoadFrom(AgentsRoot);
        Assert.Contains(registry.All, a => a.Id == "sav-produit");
        Assert.Contains(registry.All, a => a.Id == "conformite-promo");
        Assert.All(registry.All, a => Assert.False(string.IsNullOrWhiteSpace(a.SystemPrompt)));
    }

    [Fact]
    public void Governance_rejects_production_agent_without_evaluation()
    {
        var m = new AgentManifest
        {
            Id = "x", Name = "X", Purpose = "p", Status = AgentStatus.Production,
            Owners = new() { Business = "b", Tech = "t" },
        };
        Assert.Contains(AgentRegistry.Validate(m), e => e.Contains("évaluation"));
    }

    [Fact]
    public void Price_is_computed_per_million_tokens()
    {
        var price = new ModelPrice { InputPerMillion = 0.30m, OutputPerMillion = 2.50m };
        Assert.Equal(0.00055m, price.Cost(1000, 100));
    }

    [Theory]
    [InlineData("Combien de temps pour retourner un produit ?", "Retours et remboursement")]
    [InlineData("Quelle est l'autonomie de l'aspirateur ?", "Aspirateur sans fil Kerlenn Cyclone (réf. AS-CY2)")]
    [InlineData("La garantie de la cafetière pro ?", "Cafetière à filtre Kerlenn Pro 12 tasses (réf. CF-12P)")]
    public void Knowledge_search_finds_relevant_section(string question, string expectedTitle)
    {
        var (_, _, sav) = CreateRunner();
        var kb = KnowledgeBase.LoadFrom(Path.Combine(sav.BaseDirectory, sav.KnowledgeDir!));
        Assert.Equal(expectedTitle, kb.Search(question)[0].Title);
    }

    [Theory]
    [InlineData("Vous vendez des téléviseurs ?")]
    [InlineData("Nous voulons des vélos")]
    public void Knowledge_search_returns_nothing_for_out_of_scope_question(string question)
    {
        var (_, _, sav) = CreateRunner();
        var kb = KnowledgeBase.LoadFrom(Path.Combine(sav.BaseDirectory, sav.KnowledgeDir!));
        Assert.Empty(kb.Search(question));
    }

    [Fact]
    public async Task Runner_answers_from_context_and_records_usage()
    {
        var (runner, ledger, sav) = CreateRunner();

        var reply = await runner.AskAsync(sav, "alice", "Combien de jours pour retourner un produit ?");

        Assert.Contains("30 jours", reply.Answer);
        Assert.NotEmpty(reply.Sources);
        Assert.True(reply.Usage.InputTokens > 0);
        Assert.True(reply.Usage.CostUsd > 0);
        Assert.Single(await ledger.SummarizeAsync(DateOnly.FromDateTime(DateTime.UtcNow)));
    }

    [Fact]
    public async Task Runner_enforces_per_user_quota()
    {
        var (runner, _, sav) = CreateRunner();
        for (var i = 0; i < sav.Budget.MaxRequestsPerUserPerDay; i++)
            await runner.AskAsync(sav, "bob", "Livraison ?");

        await Assert.ThrowsAsync<QuotaExceededException>(() => runner.AskAsync(sav, "bob", "Livraison ?"));
        // Un autre utilisateur n'est pas bloqué.
        await runner.AskAsync(sav, "carol", "Livraison ?");
    }

    [Fact]
    public async Task Runner_enforces_a_daily_token_limit_across_agents()
    {
        var (runner, ledger, sav) = CreateRunner();
        var first = await runner.AskAsync(sav, "demo", "Livraison ?", dailyTokenLimit: 1);   // rien consommé : acceptée
        Assert.True(first.Usage.InputTokens + first.Usage.OutputTokens > 1);               // dépasse d'une réponse au plus

        var ex = await Assert.ThrowsAsync<QuotaExceededException>(() => runner.AskAsync(sav, "demo", "Retours ?", dailyTokenLimit: 1));
        Assert.Contains("tokens par jour", ex.Message);
        Assert.Single(await ledger.SummarizeForUserAsync(DateOnly.FromDateTime(DateTime.UtcNow), "demo")); // refus : rien enregistré

        // Plafond large : la question passe ; sans plafond (autres comptes) : aucune limite de tokens.
        await runner.AskAsync(sav, "demo", "Retours ?", dailyTokenLimit: 1_000_000);
        await runner.AskAsync(sav, "carol", "Retours ?");
    }

    [Fact]
    public async Task Simultaneous_questions_cannot_bypass_the_token_limit()
    {
        var (runner, ledger, sav) = CreateRunner();
        // Dix questions lancées en même temps sur un compte plafonné : une seule passe, les autres sont refusées.
        var attempts = Enumerable.Range(0, 10)
            .Select(_ => Task.Run(() => runner.AskAsync(sav, "demo", "Livraison ?", dailyTokenLimit: 1)))
            .ToList();
        var results = await Task.WhenAll(attempts.Select(async t => { try { await t; return true; } catch (QuotaExceededException) { return false; } }));

        Assert.Equal(1, results.Count(ok => ok));
        Assert.Equal(1, (await ledger.SummarizeForUserAsync(DateOnly.FromDateTime(DateTime.UtcNow), "demo")).Sum(l => l.Requests));
    }

    [Fact]
    public async Task Runner_sends_prompt_and_context_in_a_single_system_message()
    {
        var registry = AgentRegistry.LoadFrom(AgentsRoot);
        var sav = registry.Find("sav-produit")!;
        var spy = new SpyChatClient();
        var providers = new Dictionary<string, ProviderOptions> { ["fake"] = new() };
        var kb = KnowledgeBase.LoadFrom(Path.Combine(sav.BaseDirectory, sav.KnowledgeDir!));
        var runner = new AgentRunner(new ChatClientFactory(providers, clientOverride: spy), new InMemoryUsageLedger(), _ => kb,
            modelOverride: new ModelOverride("fake", "fake-model"));

        await runner.AskAsync(sav, "alice", "Délai de livraison ?");

        var system = Assert.Single(spy.LastMessages, m => m.Role == Microsoft.Extensions.AI.ChatRole.System);
        Assert.Contains("# Règles", system.Text);
        Assert.Contains("[source:", system.Text);
    }

    [Theory]
    [InlineData(true, 0.2f)]
    [InlineData(false, null)]
    public async Task Temperature_is_sent_only_to_providers_that_support_it(bool supports, float? expected)
    {
        var registry = AgentRegistry.LoadFrom(AgentsRoot);
        var sav = registry.Find("sav-produit")!;
        var spy = new SpyChatClient();
        var providers = new Dictionary<string, ProviderOptions> { ["fake"] = new() { SupportsTemperature = supports } };
        var runner = new AgentRunner(new ChatClientFactory(providers, clientOverride: spy), new InMemoryUsageLedger(),
            _ => KnowledgeBase.Empty, modelOverride: new ModelOverride("fake", "fake-model"));

        await runner.AskAsync(sav, "alice", "Bonjour");

        Assert.Equal(expected, spy.LastOptions?.Temperature);
    }

    [Fact]
    public async Task Provider_failure_is_wrapped_and_not_billed()
    {
        var registry = AgentRegistry.LoadFrom(AgentsRoot);
        var sav = registry.Find("sav-produit")!;
        var providers = new Dictionary<string, ProviderOptions>
        {
            ["gemini"] = new() { Endpoint = "https://example.invalid/", ApiKeyEnv = "EAP_TEST_MISSING_KEY" },
        };
        var ledger = new InMemoryUsageLedger();
        var runner = new AgentRunner(new ChatClientFactory(providers, _ => null), ledger, _ => KnowledgeBase.Empty);

        var ex = await Assert.ThrowsAsync<ModelProviderException>(() => runner.AskAsync(sav, "alice", "Bonjour"));
        Assert.Equal("gemini", ex.Provider);
        Assert.Empty(await ledger.SummarizeAsync(DateOnly.FromDateTime(DateTime.UtcNow)));
    }

    [Theory]
    [InlineData("""{"error":{"code":403,"message":"secret prompt text","status":"PERMISSION_DENIED"}}""", "PERMISSION_DENIED")]
    [InlineData("""{"type":"error","error":{"type":"rate_limit_error","message":"user said: mon adresse est..."}}""", "rate_limit_error")]
    [InlineData("""{"error":{"status":"contient des espaces et du texte libre"}}""", null)]
    [InlineData("pas du json", null)]
    [InlineData("""[{"error":{"code":429,"message":"quota user text","status":"RESOURCE_EXHAUSTED"}}]""", "RESOURCE_EXHAUSTED")]
    [InlineData("[]", null)]
    [InlineData("""["texte"]""", null)]
    public void Provider_error_code_is_extracted_without_free_text(string body, string? expected)
    {
        Assert.Equal(expected, ModelProviderException.ExtractErrorCode(body));
    }

    [Theory]
    [InlineData("http://serveur:8765")]
    [InlineData("http://serveur:8765/")]
    public void Private_server_address_comes_from_environment(string server)
    {
        var options = new ProviderOptions { EndpointEnv = "QWEN_API_URL", Endpoint = "v1/", ApiKeyEnv = "QWEN_API_KEY" };
        var uri = ChatClientFactory.ResolveEndpoint("qwen-local", options, name => name == "QWEN_API_URL" ? server : null);
        Assert.Equal("http://serveur:8765/v1/", uri.ToString());
    }

    [Fact]
    public void Private_server_without_address_fails_with_variable_name()
    {
        var options = new ProviderOptions { EndpointEnv = "QWEN_API_URL", Endpoint = "v1/", ApiKeyEnv = "QWEN_API_KEY" };
        var ex = Assert.Throws<InvalidOperationException>(() => ChatClientFactory.ResolveEndpoint("qwen-local", options, _ => null));
        Assert.Contains("QWEN_API_URL", ex.Message);
    }

    [Fact]
    public async Task Runner_refuses_retired_agent()
    {
        var (runner, _, sav) = CreateRunner();
        sav.Status = AgentStatus.Retired;
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.AskAsync(sav, "alice", "Bonjour"));
    }
}
