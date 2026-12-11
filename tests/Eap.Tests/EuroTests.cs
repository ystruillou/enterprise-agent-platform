using System.Net.Http.Json;
using System.Text.Json;
using Eap.Core.FinOps;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Eap.Tests;

/// <summary>Les coûts sont stockés en dollars et affichés en euros, au taux configuré.</summary>
public class EuroTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public void Converts_at_the_configured_rate_and_keeps_zero()
    {
        var euro = EuroConversion.Create(0.92123m, new DateOnly(2026, 12, 10));
        Assert.Equal(0.92123m, euro.ToEur(1m));
        Assert.Equal(0.000092m, euro.ToEur(0.0001m)); // arrondi à 6 décimales
        Assert.Equal(0m, euro.ToEur(0m));              // modèle hébergé en privé : gratuit
        Assert.Throws<ArgumentOutOfRangeException>(() => EuroConversion.Create(0m, null));
    }

    [Fact]
    public async Task Chat_and_usage_report_show_costs_in_euros()
    {
        var client = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:AgentsPath", CoreTests.AgentsRoot);
            b.UseSetting("Platform:ProviderOverride", "fake");
            b.UseSetting("Platform:EmbeddingProviderOverride", "fake");
            // Tarif fictif non nul, pour que la conversion se voie.
            b.UseSetting("Providers:fake:Prices:fake-model:InputPerMillion", "1000");
            b.UseSetting("Providers:fake:Prices:fake-model:OutputPerMillion", "1000");
            b.UseSetting("FinOps:UsdToEur", "0.5");
            b.UseSetting("FinOps:UsdToEurDate", "2026-12-10");
        }).CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "euro-user");

        var chat = await (await client.PostAsJsonAsync("/agents/sav-produit/chat", new { message = "Prix de la bouilloire ?" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var usage = chat.GetProperty("usage");
        var usd = usage.GetProperty("costUsd").GetDecimal();
        Assert.True(usd > 0);
        Assert.Equal(Math.Round(usd * 0.5m, 6), usage.GetProperty("costEur").GetDecimal());

        var report = await client.GetFromJsonAsync<JsonElement>("/finops/usage?scope=me");
        Assert.Equal(0.5m, report.GetProperty("usdToEur").GetDecimal());
        Assert.Equal("2026-12-10", report.GetProperty("rateDate").GetString());
        Assert.Equal(Math.Round(report.GetProperty("totalUsd").GetDecimal() * 0.5m, 6), report.GetProperty("totalEur").GetDecimal());
        Assert.All(report.GetProperty("lines").EnumerateArray(),
            l => Assert.Equal(Math.Round(l.GetProperty("costUsd").GetDecimal() * 0.5m, 6), l.GetProperty("costEur").GetDecimal()));
    }
}
