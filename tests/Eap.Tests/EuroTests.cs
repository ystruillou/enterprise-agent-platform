using System.Net.Http.Json;
using System.Text.Json;
using System.Net;
using Eap.Api.FinOps;
using Eap.Core.FinOps;
using Microsoft.Extensions.Logging.Abstractions;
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
            b.UseSetting("FinOps:UsdToEurSource", "");            // taux fixe : aucun appel à la BCE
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

    private const string EcbFeed = """
        <?xml version="1.0" encoding="UTF-8"?>
        <gesmes:Envelope xmlns:gesmes="http://www.gesmes.org/xml/2002-08-01" xmlns="http://www.ecb.int/vocabulary/2002-08-01/eurofxref">
          <gesmes:subject>Reference rates</gesmes:subject>
          <Cube><Cube time='2026-12-10'><Cube currency='USD' rate='1.0855'/><Cube currency='JPY' rate='162.31'/></Cube></Cube>
        </gesmes:Envelope>
        """;

    [Fact]
    public void Reads_the_dollar_rate_from_the_ecb_feed()
    {
        var rate = EcbReferenceRates.ParseUsdToEur(EcbFeed);
        Assert.Equal((0.921234m, new DateOnly(2026, 12, 10)), (rate.UsdToEur, rate.RateDate));   // 1 / 1,0855
        Assert.Throws<FormatException>(() => EcbReferenceRates.ParseUsdToEur(EcbFeed.Replace("'USD'", "'GBP'")));
        Assert.Throws<FormatException>(() => EcbReferenceRates.ParseUsdToEur(EcbFeed.Replace("1.0855", "108.55")));
    }

    [Fact]
    public void Keeps_the_most_recent_rate()
    {
        var rates = new EuroRateProvider(EuroConversion.Create(0.92m, new DateOnly(2026, 12, 10)));
        Assert.True(rates.TryUpdate(EuroConversion.Create(0.93m, new DateOnly(2026, 12, 11))));
        Assert.False(rates.TryUpdate(EuroConversion.Create(0.91m, new DateOnly(2026, 12, 9))));   // plus ancien
        Assert.False(rates.TryUpdate(EuroConversion.Create(0.93m, new DateOnly(2026, 12, 11)))); // inchangé
        Assert.False(rates.TryUpdate(EuroConversion.Create(0.95m, null)));                        // non daté
        Assert.Equal(0.93m, rates.Current.UsdToEur);
    }

    [Fact]
    public async Task Updater_applies_the_ecb_rate_and_keeps_the_last_one_on_failure()
    {
        var rates = new EuroRateProvider(EuroConversion.Create(0.9m, new DateOnly(2026, 12, 1)));
        var handler = new StubHandler(HttpStatusCode.OK, EcbFeed);
        var updater = new EuroRateUpdater(new HttpClient(handler), rates, new Uri("https://bce.test/daily.xml"),
            TimeProvider.System, NullLogger<EuroRateUpdater>.Instance);

        await updater.RefreshAsync(CancellationToken.None);
        Assert.Equal((0.921234m, new DateOnly(2026, 12, 10)), (rates.Current.UsdToEur, rates.Current.RateDate));

        handler.Status = HttpStatusCode.ServiceUnavailable;                 // BCE indisponible : pas d'exception
        await updater.RefreshAsync(CancellationToken.None);
        Assert.Equal(0.921234m, rates.Current.UsdToEur);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = status;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body) });
    }
}
