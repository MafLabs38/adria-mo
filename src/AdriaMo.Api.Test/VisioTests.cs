using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace AdriaMo.Api.Test;

/// <summary>The video room of the administrators (spec §16): who is in, and the messages two browsers use to link up.</summary>
[Trait("Category", "Integration")]
public sealed class VisioTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_room_is_for_signed_in_administrators_only()
    {
        await using var factory = new VisioFactory();
        var anonymous = factory.Client();

        (await anonymous.GetAsync("/api/v1/visio/config", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsync("/api/v1/visio/peers", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync("/api/v1/visio/peers/x", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync("/api/v1/visio/peers/x/signals", new { to = "y", type = "offer", data = "d" }, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.DeleteAsync("/api/v1/visio/peers/x", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Whoever_joins_sees_who_was_there_and_the_others_see_them_arrive_and_leave()
    {
        await using var factory = new VisioFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");

        var first = await Join(eric);
        first.Peers.Should().BeEmpty();
        var second = await Join(marie);
        second.Peers.Select(p => (p.PeerId, p.UserName)).Should().Equal((first.PeerId, "eric"));

        var news = await Poll(eric, first.PeerId, 0);
        news.Peers.Select(p => (p.PeerId, p.UserName)).Should().Equal((second.PeerId, "marie"));
        (await marie.DeleteAsync($"/api/v1/visio/peers/{second.PeerId}", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Poll(eric, first.PeerId, 0)).Peers.Should().BeEmpty();
    }

    [Fact]
    public async Task A_message_reaches_only_its_addressee_and_is_dropped_once_acknowledged()
    {
        await using var factory = new VisioFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        var paul = await factory.AdminAsync("paul");
        var (a, b, c) = (await Join(eric), await Join(marie), await Join(paul));

        (await Signal(marie, b.PeerId, a.PeerId, "offer", "{\"sdp\":1}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Signal(marie, b.PeerId, a.PeerId, "candidate", "{\"c\":2}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var received = (await Poll(eric, a.PeerId, 0)).Signals;
        received.Select(s => (s.From, s.Type, s.Data)).Should().Equal((b.PeerId, "offer", "{\"sdp\":1}"), (b.PeerId, "candidate", "{\"c\":2}"));
        (await Poll(paul, c.PeerId, 0)).Signals.Should().BeEmpty("it was not for paul");
        (await Poll(marie, b.PeerId, 0)).Signals.Should().BeEmpty("nor for the sender");
        (await Poll(eric, a.PeerId, received[0].Id)).Signals.Select(s => s.Type).Should().Equal("candidate");
        (await Poll(eric, a.PeerId, received[1].Id)).Signals.Should().BeEmpty();
    }

    [Fact]
    public async Task A_bad_message_or_a_missing_addressee_is_refused()
    {
        await using var factory = new VisioFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        var (a, b) = (await Join(eric), await Join(marie));

        (await Signal(eric, a.PeerId, b.PeerId, "hangup", "x")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Signal(eric, a.PeerId, b.PeerId, "offer", "")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Signal(eric, a.PeerId, b.PeerId, "offer", new string('x', 20_000))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Signal(eric, a.PeerId, "inconnu", "offer", "x")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Signal(eric, a.PeerId, a.PeerId, "offer", "x")).StatusCode.Should().Be(HttpStatusCode.NotFound, "no message to oneself");
        (await Signal(eric, "inconnu", b.PeerId, "offer", "x")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Nobody_can_act_for_the_browser_of_another_account()
    {
        await using var factory = new VisioFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        var (a, b) = (await Join(eric), await Join(marie));

        (await marie.GetAsync($"/api/v1/visio/peers/{a.PeerId}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Signal(marie, a.PeerId, b.PeerId, "offer", "x")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await marie.DeleteAsync($"/api/v1/visio/peers/{a.PeerId}", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Poll(eric, a.PeerId, 0)).Peers.Select(p => p.PeerId).Should().Equal(b.PeerId); // eric is still in the room: he could poll
    }

    [Fact]
    public async Task The_room_holds_four_people_and_a_place_is_free_again_once_someone_leaves()
    {
        await using var factory = new VisioFactory();
        var eric = await factory.AdminAsync("eric");
        var joined = new List<Joined>();
        for (var i = 0; i < 4; i++)
        {
            joined.Add(await Join(eric));
        }

        var fifth = await eric.PostAsync("/api/v1/visio/peers", null, Ct);
        fifth.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await fifth.Content.ReadAsStringAsync(Ct)).Should().Contain("Full");

        await eric.DeleteAsync($"/api/v1/visio/peers/{joined[0].PeerId}", Ct);
        (await eric.PostAsync("/api/v1/visio/peers", null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_browser_that_goes_silent_leaves_the_room_and_asking_for_news_keeps_it_in()
    {
        await using var factory = new VisioFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        var (a, b) = (await Join(eric), await Join(marie));

        factory.Clock.Advance(TimeSpan.FromSeconds(15));
        (await Poll(eric, a.PeerId, 0)).Peers.Should().ContainSingle("marie is still there: 15 seconds is not too long");
        factory.Clock.Advance(TimeSpan.FromSeconds(10));

        (await Poll(eric, a.PeerId, 0)).Peers.Should().BeEmpty("marie has been silent for 25 seconds");
        (await marie.GetAsync($"/api/v1/visio/peers/{b.PeerId}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Join(marie)).Peers.Should().ContainSingle("she comes back as a new browser tab");
    }

    [Fact]
    public async Task The_configuration_names_the_servers_of_the_settings_and_who_is_in_the_room()
    {
        await using var bare = new VisioFactory();
        var eric = await bare.AdminAsync("eric");
        var none = await eric.GetFromJsonAsync<ConfigDto>("/api/v1/visio/config", Ct);
        none!.IceServers.Should().BeEmpty();
        none.MaxParticipants.Should().Be(4);
        none.Occupants.Should().BeEmpty();
        none.RelayUnavailable.Should().BeFalse();

        var secret = Path.Join(Path.GetTempPath(), "adria-mo-turn-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(secret, "secret-du-relais\n", Ct);
        try
        {
            await using var configured = new VisioFactory(new()
            {
                ["Visio:StunUrls"] = "stun:stun.exemple.test:3478",
                ["Visio:TurnUrls"] = "turn:relais.exemple.test:3478",
                ["Visio:TurnSecretFile"] = secret,
            });
            var marie = await configured.AdminAsync("marie");
            await Join(marie);

            var config = await marie.GetFromJsonAsync<ConfigDto>("/api/v1/visio/config", Ct);

            config!.IceServers.Should().HaveCount(2);
            config.IceServers[0].Urls.Should().Equal("stun:stun.exemple.test:3478");
            config.IceServers[0].Credential.Should().BeNull();
            config.IceServers[1].Urls.Should().Equal("turn:relais.exemple.test:3478");
            var expires = configured.Clock.GetUtcNow().AddHours(8).ToUnixTimeSeconds();
            config.IceServers[1].UserName.Should().Be($"{expires}:marie");
            config.IceServers[1].Credential.Should().NotBeNullOrEmpty().And.NotContain("secret-du-relais", "the secret itself never leaves the back end");
            config.Occupants.Should().Equal("marie");
            config.RelayUnavailable.Should().BeFalse();
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [Fact]
    public async Task A_relay_secret_that_cannot_be_read_leaves_the_relay_out_and_says_so_without_stopping_the_room()
    {
        await using var factory = new VisioFactory(new()
        {
            ["Visio:StunUrls"] = "stun:stun.exemple.test:3478",
            ["Visio:TurnUrls"] = "turn:relais.exemple.test:3478",
            ["Visio:TurnSecretFile"] = Path.Join(Path.GetTempPath(), "adria-mo-no-such-secret"),
        });
        var eric = await factory.AdminAsync("eric");

        var config = await eric.GetFromJsonAsync<ConfigDto>("/api/v1/visio/config", Ct);

        config!.RelayUnavailable.Should().BeTrue();
        config.IceServers.Should().ContainSingle().Which.Urls.Should().Equal("stun:stun.exemple.test:3478");
        (await eric.PostAsync("/api/v1/visio/peers", null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_blank_relay_secret_leaves_the_relay_out_like_a_missing_one()
    {
        var secret = Path.Join(Path.GetTempPath(), "adria-mo-turn-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(secret, " \n", Ct);
        try
        {
            await using var factory = new VisioFactory(new()
            {
                ["Visio:TurnUrls"] = "turn:relais.exemple.test:3478",
                ["Visio:TurnSecretFile"] = secret,
            });
            var eric = await factory.AdminAsync("eric");

            var config = await eric.GetFromJsonAsync<ConfigDto>("/api/v1/visio/config", Ct);

            config!.RelayUnavailable.Should().BeTrue();
            config.IceServers.Should().BeEmpty();
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [Fact]
    public async Task Messages_waiting_for_a_browser_are_limited_and_the_oldest_are_dropped()
    {
        await using var factory = new VisioFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        var (a, b) = (await Join(eric), await Join(marie));
        for (var i = 1; i <= 201; i++)
        {
            (await Signal(marie, b.PeerId, a.PeerId, "candidate", $"c{i}")).EnsureSuccessStatusCode();
        }

        var waiting = (await Poll(eric, a.PeerId, 0)).Signals;

        waiting.Should().HaveCount(200);
        waiting[0].Data.Should().Be("c2", "the oldest was dropped");
        waiting[^1].Data.Should().Be("c201");
    }

    private static async Task<Joined> Join(HttpClient client)
    {
        var response = await client.PostAsync("/api/v1/visio/peers", null, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Joined>(Ct))!;
    }

    private static async Task<News> Poll(HttpClient client, string peerId, int after) =>
        (await client.GetFromJsonAsync<News>($"/api/v1/visio/peers/{peerId}?after={after}", Ct))!;

    private static Task<HttpResponseMessage> Signal(HttpClient client, string peerId, string to, string type, string data) =>
        client.PostAsJsonAsync($"/api/v1/visio/peers/{peerId}/signals", new { to, type, data }, Ct);

    private sealed record Peer(string PeerId, string UserName);

    private sealed record Joined(string PeerId, Peer[] Peers);

    private sealed record SignalDto(int Id, string From, string Type, string Data);

    private sealed record News(Peer[] Peers, SignalDto[] Signals);

    private sealed record IceServer(string[] Urls, string? UserName, string? Credential);

    private sealed record ConfigDto(IceServer[] IceServers, int MaxParticipants, string[] Occupants, bool RelayUnavailable);

    private sealed class VisioFactory(Dictionary<string, string?>? settings = null) : AdriaMoFactory
    {
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero));

        protected override IDictionary<string, string?> Settings => settings ?? [];

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));
        }
    }
}
