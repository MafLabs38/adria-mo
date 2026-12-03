using System.Net;
using System.Net.Http.Json;
using AdriaMo.Api.Chat;
using AdriaMo.Api.Data;
using AdriaMo.Api.Mails;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace AdriaMo.Api.Test;

/// <summary>The messaging between administrators (spec §15): the shared thread, what each has read, the reminder mail.</summary>
[Trait("Category", "Integration")]
public sealed class ChatTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_thread_is_for_signed_in_administrators_only()
    {
        await using var factory = new ChatFactory();
        var anonymous = factory.Client();

        (await anonymous.GetAsync("/api/v1/chat/messages", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync("/api/v1/chat/messages", new { text = "salut" }, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync("/api/v1/chat/state", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 15, email = "a@exemple.test" }, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Administrators_write_in_one_thread_and_each_sees_which_messages_are_theirs()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");

        (await Send(eric, "Le technicien passe jeudi.")).StatusCode.Should().Be(HttpStatusCode.Created);
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        (await Send(marie, "  Merci, je préviens la loge.  ")).StatusCode.Should().Be(HttpStatusCode.Created);

        var seenByEric = await Messages(eric);
        seenByEric.Select(m => (m.Author, m.Text, m.Mine)).Should().Equal(("eric", "Le technicien passe jeudi.", true), ("marie", "Merci, je préviens la loge.", false));
        (await Messages(marie)).Select(m => m.Mine).Should().Equal(false, true);
    }

    [Fact]
    public async Task A_message_must_have_a_text_of_reasonable_length()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");

        (await Send(eric, "   ")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Send(eric, new string('x', 2001))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Messages(eric)).Should().BeEmpty();
    }

    [Fact]
    public async Task Only_new_messages_come_back_when_the_page_asks_for_those_after_the_last_it_has()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        var first = await (await Send(eric, "un")).Content.ReadFromJsonAsync<MessageDto>(Ct);
        await Send(eric, "deux");
        await Send(eric, "trois");

        var later = await eric.GetFromJsonAsync<MessageDto[]>($"/api/v1/chat/messages?after={first!.Id}", Ct);

        later!.Select(m => m.Text).Should().Equal("deux", "trois");
    }

    [Fact]
    public async Task Messages_of_the_others_are_unread_until_read_and_my_own_never_are()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        await Send(eric, "un");
        await Send(eric, "deux");
        var third = await (await Send(eric, "trois")).Content.ReadFromJsonAsync<MessageDto>(Ct);

        (await State(eric)).Unread.Should().Be(0, "I wrote them");
        (await State(marie)).Unread.Should().Be(3);

        (await marie.PostAsJsonAsync("/api/v1/chat/read", new { upTo = third!.Id - 1 }, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await State(marie)).Unread.Should().Be(1);

        (await marie.PostAsJsonAsync("/api/v1/chat/read", new { upTo = 1 }, Ct)).EnsureSuccessStatusCode();
        (await State(marie)).Unread.Should().Be(1, "reading never goes backwards");

        (await marie.PostAsJsonAsync("/api/v1/chat/read", new { upTo = 9999 }, Ct)).EnsureSuccessStatusCode();
        var state = await State(marie);
        state.Unread.Should().Be(0);
        state.LastReadMessageId.Should().Be(third.Id, "nor past the last message");
    }

    [Fact]
    public async Task Answering_marks_everything_before_as_read()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        await Send(eric, "une question");
        (await State(marie)).Unread.Should().Be(1);

        await Send(marie, "la réponse");

        (await State(marie)).Unread.Should().Be(0);
        (await State(eric)).Unread.Should().Be(1);
    }

    [Fact]
    public async Task The_reminder_settings_are_kept_per_administrator_and_checked()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");

        var initial = await eric.GetFromJsonAsync<SettingsDto>("/api/v1/chat/settings", Ct);
        initial!.ReminderMinutes.Should().BeNull();
        initial.MailAvailable.Should().BeTrue();
        initial.Delays.Should().Equal(15, 60, 240);

        (await eric.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 60, email = "Eric@Exemple.test" }, Ct)).EnsureSuccessStatusCode();
        (await eric.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 7, email = "eric@exemple.test" }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await eric.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 15, email = "" }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var saved = await eric.GetFromJsonAsync<SettingsDto>("/api/v1/chat/settings", Ct);
        (saved!.ReminderMinutes, saved.Email).Should().Be((60, "eric@exemple.test"));
        (await marie.GetFromJsonAsync<SettingsDto>("/api/v1/chat/settings", Ct))!.ReminderMinutes.Should().BeNull();
    }

    [Fact]
    public async Task A_reminder_is_sent_once_when_messages_wait_longer_than_the_delay_and_says_nothing_of_their_content()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        (await marie.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 15, email = "marie@exemple.test" }, Ct)).EnsureSuccessStatusCode();
        await Send(eric, "Le code de la porte est 4521.");
        var notifier = factory.Notifier;

        factory.Clock.Advance(TimeSpan.FromMinutes(10));
        await notifier.TickAsync(Ct);
        factory.Transport.Sent.Should().BeEmpty("only ten minutes have passed");

        factory.Clock.Advance(TimeSpan.FromMinutes(6));
        await notifier.TickAsync(Ct);
        await notifier.TickAsync(Ct);

        var mail = factory.Transport.Sent.Should().ContainSingle().Subject;
        mail.To.Should().Equal("marie@exemple.test");
        mail.From.Should().Be("asso@exemple.test");
        mail.Subject.Should().Contain("un message");
        mail.Body.Should().Contain("1 message vous attend").And.Contain("eric").And.Contain("https://admin.exemple.test/#/messagerie");
        mail.Body.Should().NotContain("4521", "the mail says that something waits, never what it says");
    }

    [Fact]
    public async Task Reading_in_time_prevents_the_reminder_and_a_new_run_of_unread_messages_gives_a_new_one()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        (await marie.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 15, email = "marie@exemple.test" }, Ct)).EnsureSuccessStatusCode();
        var notifier = factory.Notifier;

        await Send(eric, "premier");
        factory.Clock.Advance(TimeSpan.FromMinutes(10));
        (await marie.PostAsJsonAsync("/api/v1/chat/read", new { upTo = 9999 }, Ct)).EnsureSuccessStatusCode();
        factory.Clock.Advance(TimeSpan.FromMinutes(20));
        await notifier.TickAsync(Ct);
        factory.Transport.Sent.Should().BeEmpty("it was read in time");

        await Send(eric, "deuxième");
        factory.Clock.Advance(TimeSpan.FromMinutes(20));
        await notifier.TickAsync(Ct);
        factory.Transport.Sent.Should().HaveCount(1);

        await Send(eric, "troisième");
        factory.Clock.Advance(TimeSpan.FromMinutes(20));
        await notifier.TickAsync(Ct);
        factory.Transport.Sent.Should().HaveCount(1, "the same run of unread messages gives only one mail");
    }

    [Fact]
    public async Task Without_a_reminder_asked_nothing_is_sent()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        _ = await factory.AdminAsync("marie");
        var notifier = factory.Notifier;
        await Send(eric, "bonjour");
        factory.Clock.Advance(TimeSpan.FromHours(10));
        await notifier.TickAsync(Ct);
        factory.Transport.Sent.Should().BeEmpty("marie asked for nothing");
    }

    [Fact]
    public async Task Without_a_mail_server_the_page_is_told_and_no_reminder_leaves()
    {
        await using var factory = new ChatFactory(configured: false);
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        (await marie.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 15, email = "marie@exemple.test" }, Ct)).EnsureSuccessStatusCode();
        (await marie.GetFromJsonAsync<SettingsDto>("/api/v1/chat/settings", Ct))!.MailAvailable.Should().BeFalse();
        var notifier = factory.Notifier;
        await Send(eric, "bonjour");
        factory.Clock.Advance(TimeSpan.FromHours(10));

        await notifier.TickAsync(Ct);

        factory.Transport.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task A_refused_address_is_not_tried_again_for_the_same_messages_does_not_stop_the_others_and_is_shown()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        var paul = await factory.AdminAsync("paul");
        foreach (var (client, address) in new[] { (marie, "marie@exemple.test"), (paul, "paul@exemple.test") })
        {
            (await client.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 15, email = address }, Ct)).EnsureSuccessStatusCode();
        }

        await Send(eric, "bonjour");
        factory.Transport.RefusedAddress = "marie@exemple.test";
        var notifier = factory.Notifier;
        factory.Clock.Advance(TimeSpan.FromMinutes(20));

        await notifier.TickAsync(Ct);
        factory.Transport.Sent.Select(m => m.To[0]).Should().Equal("paul@exemple.test");
        (await marie.GetFromJsonAsync<SettingsDto>("/api/v1/chat/settings", Ct))!.ReminderError.Should().NotBeNullOrEmpty();
        (await paul.GetFromJsonAsync<SettingsDto>("/api/v1/chat/settings", Ct))!.ReminderError.Should().BeNull();

        factory.Transport.RefusedAddress = null;
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await notifier.TickAsync(Ct);
        factory.Transport.Sent.Select(m => m.To[0]).Should().Equal("paul@exemple.test"); // marie is not tried again for the same messages

        // Reading, then new messages: a new run, and this time it leaves and the failure is forgotten.
        (await marie.PostAsJsonAsync("/api/v1/chat/read", new { upTo = 9999 }, Ct)).EnsureSuccessStatusCode();
        await Send(eric, "encore");
        factory.Clock.Advance(TimeSpan.FromMinutes(20));
        await notifier.TickAsync(Ct);
        factory.Transport.Sent.Select(m => m.To[0]).Should().Equal("paul@exemple.test", "marie@exemple.test");
        (await marie.GetFromJsonAsync<SettingsDto>("/api/v1/chat/settings", Ct))!.ReminderError.Should().BeNull();
    }

    [Fact]
    public async Task A_corrected_address_clears_the_failure_and_gets_the_reminder_that_did_not_leave()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        var marie = await factory.AdminAsync("marie");
        (await marie.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 15, email = "marie@exemple.test" }, Ct)).EnsureSuccessStatusCode();
        await Send(eric, "bonjour");
        factory.Transport.RefusedAddress = "marie@exemple.test";
        var notifier = factory.Notifier;
        factory.Clock.Advance(TimeSpan.FromMinutes(20));
        await notifier.TickAsync(Ct);
        (await marie.GetFromJsonAsync<SettingsDto>("/api/v1/chat/settings", Ct))!.ReminderError.Should().NotBeNullOrEmpty();

        // The same settings saved again change nothing: the failure stays.
        (await marie.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 15, email = "marie@exemple.test" }, Ct)).EnsureSuccessStatusCode();
        (await marie.GetFromJsonAsync<SettingsDto>("/api/v1/chat/settings", Ct))!.ReminderError.Should().NotBeNullOrEmpty();

        (await marie.PutAsJsonAsync("/api/v1/chat/settings", new { reminderMinutes = 15, email = "marie.dupont@exemple.test" }, Ct)).EnsureSuccessStatusCode();
        (await marie.GetFromJsonAsync<SettingsDto>("/api/v1/chat/settings", Ct))!.ReminderError.Should().BeNull();
        await notifier.TickAsync(Ct);

        factory.Transport.Sent.Select(m => m.To[0]).Should().Equal("marie.dupont@exemple.test");
    }

    [Fact]
    public async Task The_thread_shows_the_newest_messages_in_order_and_the_following_ones_come_after()
    {
        await using var factory = new ChatFactory();
        var eric = await factory.AdminAsync("eric");
        await Send(eric, "premier");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdriaMoDbContext>();
            var author = await db.ChatMessages.Select(m => m.AuthorId).FirstAsync(Ct);
            db.ChatMessages.AddRange(Enumerable.Range(2, ChatEndpoints.PageSize).Select(n =>
                new ChatMessage { AuthorId = author, Text = $"message {n}", CreatedAt = factory.Clock.GetUtcNow() }));
            await db.SaveChangesAsync(Ct);
        }

        var page = await Messages(eric);

        page.Should().HaveCount(ChatEndpoints.PageSize);
        page.Select(m => m.Text).First().Should().Be("message 2", "the oldest message has gone out of the page");
        page.Select(m => m.Text).Last().Should().Be($"message {ChatEndpoints.PageSize + 1}");
        page.Select(m => m.Id).Should().BeInAscendingOrder();
        await Send(eric, "dernier");
        (await eric.GetFromJsonAsync<MessageDto[]>($"/api/v1/chat/messages?after={page[^1].Id}", Ct))!.Select(m => m.Text).Should().Equal("dernier");
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, string text) =>
        client.PostAsJsonAsync("/api/v1/chat/messages", new { text }, Ct);

    private static async Task<MessageDto[]> Messages(HttpClient client) =>
        (await client.GetFromJsonAsync<MessageDto[]>("/api/v1/chat/messages", Ct))!;

    private static async Task<StateDto> State(HttpClient client) =>
        (await client.GetFromJsonAsync<StateDto>("/api/v1/chat/state", Ct))!;

    private sealed record MessageDto(int Id, string Author, string Text, DateTimeOffset CreatedAt, bool Mine);

    private sealed record StateDto(int Unread, int LastReadMessageId);

    private sealed record SettingsDto(int? ReminderMinutes, string? Email, bool MailAvailable, int[] Delays, string? ReminderError);

    private sealed class RecordingTransport : IMailTransport
    {
        public List<OutgoingMail> Sent { get; } = [];

        /// <summary>An address the server refuses, as a real one does for a mailbox that does not exist.</summary>
        public string? RefusedAddress { get; set; }

        public Task SendAsync(OutgoingMail mail, CancellationToken cancellationToken)
        {
            if (mail.To.Contains(RefusedAddress))
            {
                throw new IOException("refused");
            }

            Sent.Add(mail);
            return Task.CompletedTask;
        }
    }

    private sealed class ChatFactory(bool configured = true) : AdriaMoFactory
    {
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero));

        public RecordingTransport Transport { get; } = new();

        /// <summary>The notifier, to look at by hand: its own timer does not run (see <see cref="ConfigureWebHost"/>).</summary>
        public ChatNotifier Notifier => Services.GetRequiredService<ChatNotifier>();

        protected override IDictionary<string, string?> Settings => configured
            ? new Dictionary<string, string?>
            {
                ["Mail:Host"] = "smtp.exemple.test",
                ["Mail:From"] = "asso@exemple.test",
                ["Mail:AdminUrl"] = "https://admin.exemple.test",
            }
            : new Dictionary<string, string?>();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton<IMailTransport>(Transport);

                // The loops that wake up on the fake clock (publisher, mail scheduler, notifier) would race with the looks the test
                // asks for: each one is registered through a factory, the others (migration, accounts) by type, and stay.
                foreach (var loop in services.Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationFactory is not null).ToList())
                {
                    services.Remove(loop);
                }
            });
        }
    }
}
