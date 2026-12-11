using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Eap.Api.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Eap.Tests;

/// <summary>Mode Local : comptes déclarés dans la configuration, connexion par mot de passe, session par cookie.</summary>
public class LocalAuthTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    // Mot de passe temporaire d'un compte fictif : il n'existe qu'en mémoire, le temps des tests, puis est détruit.
    private static readonly string AliceHash = PasswordHasher.Hash("mot-de-passe-alice");

    private HttpClient LocalClient(string? admin = null) => factory
        .WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:AgentsPath", CoreTests.AgentsRoot);
            b.UseSetting("Platform:ProviderOverride", "fake");
            b.UseSetting("Platform:EmbeddingProviderOverride", "fake");
            b.UseSetting("Auth:Mode", "Local");
            b.UseSetting("Auth:Users:0:Id", "alice");
            b.UseSetting("Auth:Users:0:PasswordHash", AliceHash);
            if (admin is not null) b.UseSetting("Auth:Admins:0", admin);
        })
        // HTTPS : le cookie de session est marqué Secure, il n'est jamais renvoyé en HTTP clair.
        .CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });

    private static Task<HttpResponseMessage> Login(HttpClient client, string user, string password) =>
        client.PostAsJsonAsync("/auth/login", new { userId = user, password });

    [Fact]
    public void Password_hash_verifies_only_the_right_password()
    {
        Assert.True(PasswordHasher.Verify("mot-de-passe-alice", AliceHash));
        Assert.False(PasswordHasher.Verify("mot-de-passe-alicE", AliceHash));
        Assert.False(PasswordHasher.Verify("mot-de-passe-alice", "pas-une-empreinte"));
        Assert.NotEqual(AliceHash, PasswordHasher.Hash("mot-de-passe-alice")); // sel aléatoire
    }

    [Fact]
    public async Task Without_a_session_data_routes_are_refused_and_the_free_header_is_ignored()
    {
        var client = LocalClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "je-me-fais-passer-pour-un-autre");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/agents")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }

    [Theory]
    [InlineData("alice", "mauvais")]
    [InlineData("inconnu", "mot-de-passe-alice")]
    public async Task Wrong_credentials_are_refused_with_the_same_message(string user, string password)
    {
        var response = await Login(LocalClient(), user, password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Identifiant ou mot de passe incorrect", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task After_login_the_user_can_chat_and_logout_ends_the_session()
    {
        var client = LocalClient();
        Assert.Equal(HttpStatusCode.NoContent, (await Login(client, "ALICE", "mot-de-passe-alice")).StatusCode);

        var me = await client.GetFromJsonAsync<JsonElement>("/me");
        Assert.Equal("alice", me.GetProperty("userId").GetString()); // identifiant tel que déclaré, casse comprise
        Assert.Equal("Local", me.GetProperty("authMode").GetString());
        Assert.False(me.GetProperty("isAdmin").GetBoolean());

        var chat = await client.PostAsJsonAsync("/agents/sav-produit/chat", new { message = "Prix de la bouilloire ?" });
        Assert.Equal(HttpStatusCode.OK, chat.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/finops/usage?scope=all")).StatusCode);

        await client.PostAsync("/auth/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/me")).StatusCode);
    }

    [Fact]
    public async Task Each_user_sees_only_their_own_costs_and_an_admin_sees_everyone()
    {
        // Un seul serveur, deux comptes : bob est administrateur, alice non.
        // Mot de passe temporaire d'un compte fictif : il n'existe qu'en mémoire, le temps du test, puis est détruit.
        var bobHash = PasswordHasher.Hash("mot-de-passe-bob");
        var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:AgentsPath", CoreTests.AgentsRoot);
            b.UseSetting("Platform:ProviderOverride", "fake");
            b.UseSetting("Platform:EmbeddingProviderOverride", "fake");
            b.UseSetting("Auth:Mode", "Local");
            b.UseSetting("Auth:Users:0:Id", "alice");
            b.UseSetting("Auth:Users:0:PasswordHash", AliceHash);
            b.UseSetting("Auth:Users:1:Id", "bob");
            b.UseSetting("Auth:Users:1:PasswordHash", bobHash);
            b.UseSetting("Auth:Admins:0", "bob");
        });
        HttpClient Client() => app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        var alice = Client();
        var bob = Client();
        await Login(alice, "alice", "mot-de-passe-alice");
        await Login(bob, "bob", "mot-de-passe-bob");
        await bob.PostAsJsonAsync("/agents/sav-produit/chat", new { message = "Prix de la bouilloire ?" });
        await bob.PostAsJsonAsync("/agents/sav-produit/chat", new { message = "Délai de livraison ?" });
        await alice.PostAsJsonAsync("/agents/sav-produit/chat", new { message = "Garantie de la lampe ?" });

        static int Requests(JsonElement report) => report.GetProperty("lines").EnumerateArray().Sum(l => l.GetProperty("requests").GetInt32());

        var aliceView = await alice.GetFromJsonAsync<JsonElement>("/finops/usage");
        Assert.Equal("me", aliceView.GetProperty("scope").GetString());
        Assert.Equal(1, Requests(aliceView));                                       // ses requêtes, pas celles de bob
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync("/finops/usage?scope=all")).StatusCode);

        var bobAll = await bob.GetFromJsonAsync<JsonElement>("/finops/usage");      // administrateur : tous par défaut
        Assert.Equal(("all", 3), (bobAll.GetProperty("scope").GetString(), Requests(bobAll)));
        Assert.Equal(2, Requests(await bob.GetFromJsonAsync<JsonElement>("/finops/usage?scope=me")));
    }

    [Fact]
    public async Task A_shared_account_is_held_to_its_daily_token_limit()
    {
        // Mot de passe temporaire d'un compte fictif : il n'existe qu'en mémoire, le temps du test, puis est détruit.
        var demoHash = PasswordHasher.Hash("mot-de-passe-demo");
        var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:AgentsPath", CoreTests.AgentsRoot);
            b.UseSetting("Platform:ProviderOverride", "fake");
            b.UseSetting("Platform:EmbeddingProviderOverride", "fake");
            b.UseSetting("Auth:Mode", "Local");
            b.UseSetting("Auth:Users:0:Id", "alice");
            b.UseSetting("Auth:Users:0:PasswordHash", AliceHash);
            b.UseSetting("Auth:Users:1:Id", "demo");
            b.UseSetting("Auth:Users:1:PasswordHash", demoHash);
            b.UseSetting("Auth:Users:1:DailyTokenLimit", "100");
        });
        HttpClient Client() => app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        var demo = Client();
        var alice = Client();
        await Login(demo, "demo", "mot-de-passe-demo");
        await Login(alice, "alice", "mot-de-passe-alice");

        var me = await demo.GetFromJsonAsync<JsonElement>("/me");
        Assert.Equal(100, me.GetProperty("dailyTokenLimit").GetInt64());
        Assert.Equal(JsonValueKind.Null, (await alice.GetFromJsonAsync<JsonElement>("/me")).GetProperty("dailyTokenLimit").ValueKind);

        Assert.Equal(HttpStatusCode.OK, (await demo.PostAsJsonAsync("/agents/sav-produit/chat", new { message = "Livraison ?" })).StatusCode);
        var refused = await demo.PostAsJsonAsync("/agents/conformite-promo/chat", new { message = "Relisez : « soldes »" }); // tous agents confondus
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("tokens par jour", await refused.Content.ReadAsStringAsync());

        // Les autres comptes ne sont pas concernés.
        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsJsonAsync("/agents/sav-produit/chat", new { message = "Livraison ?" })).StatusCode);
    }

    [Fact]
    public async Task Repeated_login_attempts_are_slowed_down()
    {
        var client = LocalClient();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 11; i++) statuses.Add((await Login(client, "alice", "mauvais")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }

    /// <summary>Serveur dont les clés de session sont sur disque : un cookie émis par l'un est lisible par l'autre.</summary>
    private HttpClient ClientSharingKeys(string keysPath, string aliceHash) => factory
        .WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:AgentsPath", CoreTests.AgentsRoot);
            b.UseSetting("Platform:ProviderOverride", "fake");
            b.UseSetting("Auth:Mode", "Local");
            b.UseSetting("Auth:KeysPath", keysPath);
            b.UseSetting("Auth:Users:0:Id", "alice");
            b.UseSetting("Auth:Users:0:PasswordHash", aliceHash);
        })
        .CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });

    [Fact]
    public async Task An_open_session_ends_when_the_password_changes()
    {
        var keys = Directory.CreateTempSubdirectory("eap-keys-").FullName;
        try
        {
            var login = await Login(ClientSharingKeys(keys, AliceHash), "alice", "mot-de-passe-alice");
            var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("eap_session=")).Split(';')[0];

            async Task<HttpStatusCode> MeWith(HttpClient client)
            {
                var request = new HttpRequestMessage(HttpMethod.Get, "/me");
                request.Headers.Add("Cookie", cookie);
                return (await client.SendAsync(request)).StatusCode;
            }

            Assert.Equal(HttpStatusCode.OK, await MeWith(ClientSharingKeys(keys, AliceHash)));            // même compte : accepté
            // Mot de passe temporaire d'un compte fictif : il n'existe qu'en mémoire, le temps du test, puis est détruit.
            Assert.Equal(HttpStatusCode.Unauthorized,
                await MeWith(ClientSharingKeys(keys, PasswordHasher.Hash("nouveau-mot-de-passe"))));      // mot de passe changé : refusé
        }
        finally { Directory.Delete(keys, recursive: true); }
    }

    private sealed class MovableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Theory]
    [InlineData(1, HttpStatusCode.OK)]
    [InlineData(13, HttpStatusCode.Unauthorized)] // au-delà de 12 h depuis la connexion, même si la session a été prolongée
    public async Task A_session_cannot_outlive_the_maximum_lifetime(int hoursLater, HttpStatusCode expected)
    {
        var clock = new MovableClock();
        var client = factory
            .WithWebHostBuilder(b =>
            {
                b.UseSetting("Platform:AgentsPath", CoreTests.AgentsRoot);
                b.UseSetting("Platform:ProviderOverride", "fake");
                b.UseSetting("Auth:Mode", "Local");
                b.UseSetting("Auth:Users:0:Id", "alice");
                b.UseSetting("Auth:Users:0:PasswordHash", AliceHash);
                b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock));
            })
            .CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        await Login(client, "alice", "mot-de-passe-alice");

        clock.Now += TimeSpan.FromHours(hoursLater);

        Assert.Equal(expected, (await client.GetAsync("/me")).StatusCode);
    }

    [Fact]
    public void Local_mode_without_accounts_refuses_to_start()
    {
        var ex = Assert.ThrowsAny<Exception>(() => factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:AgentsPath", CoreTests.AgentsRoot);
            b.UseSetting("Auth:Mode", "Local");
        }).CreateClient());
        Assert.Contains("Auth:Users", ex.ToString());
    }
}
