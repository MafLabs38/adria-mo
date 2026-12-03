using System.Net;
using System.Net.Http.Json;
using AdriaMo.Api.Data;
using AdriaMo.Api.Mails;
using AdriaMo.Api.Photos;
using AdriaMo.Core.Mails;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace AdriaMo.Api.Test;

/// <summary>The planned mails (spec §9), on a simulated clock and a transport that keeps what it is given.</summary>
[Trait("Category", "Integration")]
public sealed class MailTests
{
    private const string To = "gestion@exemple.test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_mail_pages_are_for_signed_in_administrators_only()
    {
        await using var factory = new MailFactory();

        (await factory.Client().GetAsync("/api/v1/mail/info", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.Client().GetAsync("/api/v1/mail/routines", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.Client().PostAsync("/api/v1/mail/routines/1/send", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_info_tells_whether_mail_is_set_up_and_which_variables_a_template_may_use()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("info");

        var info = (await admin.GetFromJsonAsync<MailInfo>("/api/v1/mail/info", Ct))!;

        info.Configured.Should().BeTrue();
        info.From.Should().Be("asso@exemple.test");
        info.HasPublicLink.Should().BeTrue();
        info.Placeholders.Should().Contain(["date", "nombreOuverts", "lienPublic"]);
    }

    [Fact]
    public async Task A_routine_with_problems_is_refused_with_a_code_per_field()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("refuse");

        var response = await admin.PostAsJsonAsync("/api/v1/mail/routines", Request(name: "", to: "pas-une-adresse", subject: "Le {{datte}}", frequency: "daily", sendTime: "9h"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var errors = (await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>(Ct))!.Errors;
        errors["name"].Should().Equal("Required");
        errors["to"].Should().Equal("Invalid:pas-une-adresse");
        errors["subject"].Should().Equal("UnknownPlaceholder:datte");
        errors["frequency"].Should().Equal("Unknown");
        errors["sendTime"].Should().Equal("Invalid");
    }

    [Fact]
    public async Task A_routine_is_created_listed_changed_and_deleted_with_its_addresses_cleaned()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("cycle");

        var created = await CreateAsync(admin, to: "Gestion@Exemple.test, gestion@exemple.test", cc: "suivi@exemple.test");
        created.To.Should().Be(To);
        created.Cc.Should().Be("suivi@exemple.test");
        created.Frequency.Should().Be("weekly");
        created.NextSend.Should().Be("2026-12-07T09:00");

        var changed = await admin.PutAsJsonAsync($"/api/v1/mail/routines/{created.Id}", Request(name: "Point du mois", frequency: "monthly", dayOfMonth: 15), Ct);
        changed.EnsureSuccessStatusCode();
        var listed = (await admin.GetFromJsonAsync<MailRoutineDto[]>("/api/v1/mail/routines", Ct))!;
        listed.Should().ContainSingle().Which.Should().Match<MailRoutineDto>(r => r.Name == "Point du mois" && r.Frequency == "monthly" && r.NextSend == "2026-12-15T09:00");

        (await admin.DeleteAsync($"/api/v1/mail/routines/{created.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.DeleteAsync($"/api/v1/mail/routines/{created.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PutAsJsonAsync($"/api/v1/mail/routines/{created.Id}", Request(), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetFromJsonAsync<MailRoutineDto[]>("/api/v1/mail/routines", Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_preview_is_the_mail_that_would_leave_with_the_published_copies_of_new_photos_and_no_private_constat()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("apercu");
        var shown = await ConstatApiTests.CreateAsync(admin);
        var hidden = await ConstatApiTests.CreateAsync(admin, isPublic: false);
        (await ConstatApiTests.PostPieceAsync(admin, shown, TestPhotos.Jpeg(gps: true))).EnsureSuccessStatusCode();
        (await ConstatApiTests.PostPieceAsync(admin, hidden, TestPhotos.Jpeg(colour: new SkiaSharp.SKColor(1, 2, 3)))).EnsureSuccessStatusCode();
        var routine = await CreateAsync(admin, subject: "Constats du {{date}}\nBcc: x@exemple.test", body: "{{nombreOuverts}} ouverts :\n{{constatsOuverts}}\nPhotos : {{photosJointes}}\n{{lienPublic}}");

        var preview = (await (await admin.PostAsync($"/api/v1/mail/routines/{routine.Id}/preview", null, Ct)).Content.ReadFromJsonAsync<MailPreview>(Ct))!;

        preview.Configured.Should().BeTrue();
        preview.From.Should().Be("asso@exemple.test");
        preview.To.Should().Equal(To);
        preview.Subject.Should().Be("Constats du jeudi 3 décembre 2026 Bcc: x@exemple.test", "a subject is one line");
        preview.Body.Should().Contain("1 ouverts").And.Contain($"n° {shown} : Porte du hall forcée")
            .And.Contain($"https://exemple.test/constats/constat/?n={shown}").And.Contain("Photos : 1").And.NotContain($"n° {hidden}");
        preview.Attachments.Should().Equal($"constat-{shown}-1.jpg");
        preview.ConstatIds.Should().Equal(shown);
    }

    [Fact]
    public async Task Sending_now_hands_the_mail_to_the_server_with_the_published_copy_never_the_original_and_writes_the_history()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("envoie");
        var number = await ConstatApiTests.CreateAsync(admin);
        (await ConstatApiTests.PostPieceAsync(admin, number, TestPhotos.Jpeg(gps: true))).EnsureSuccessStatusCode();
        var routine = await CreateAsync(admin, to: To, cc: "suivi@exemple.test", bcc: "archive@exemple.test");

        (await admin.PostAsync($"/api/v1/mail/routines/{routine.Id}/send", null, Ct)).EnsureSuccessStatusCode();

        var mail = factory.Transport.Sent.Should().ContainSingle().Subject;
        mail.To.Should().Equal(To);
        mail.Cc.Should().Equal("suivi@exemple.test");
        mail.Bcc.Should().Equal("archive@exemple.test");
        var attachment = mail.Attachments.Should().ContainSingle().Subject;
        attachment.FileName.Should().Be($"constat-{number}-1.jpg");
        attachment.Path.Should().StartWith(Path.Join(factory.DataFolder, PhotoIntake.DerivedFolder));
        File.Exists(attachment.Path).Should().BeTrue();
        var history = (await admin.GetFromJsonAsync<MailLogDto[]>("/api/v1/mail/history", Ct))!;
        history.Should().ContainSingle().Which.Should().Match<MailLogDto>(l =>
            l.Succeeded && l.Kind == "manual" && l.Recipients == 3 && l.Photos == 1 && l.Error == null && l.RoutineName == "Point du lundi");
        history[0].ConstatIds.Should().Equal(number);
    }

    [Fact]
    public async Task What_was_sent_is_new_only_once()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("une-fois");
        var routine = await CreateAsync(admin, body: "Nouveaux : {{nombreNouveaux}}");
        var number = await ConstatApiTests.CreateAsync(admin);
        (await ConstatApiTests.PostPieceAsync(admin, number, TestPhotos.Jpeg())).EnsureSuccessStatusCode();
        var first = await PreviewAsync(admin, routine.Id);
        first.Body.Should().Be("Nouveaux : 1");
        first.Attachments.Should().HaveCount(1);

        (await admin.PostAsync($"/api/v1/mail/routines/{routine.Id}/send", null, Ct)).EnsureSuccessStatusCode();
        factory.Clock.Advance(TimeSpan.FromMinutes(5));

        var second = await PreviewAsync(admin, routine.Id);
        second.Body.Should().Be("Nouveaux : 0");
        second.Attachments.Should().BeEmpty();
    }

    [Fact]
    public async Task A_failure_is_answered_recorded_and_shown_on_the_routine()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("echoue");
        var routine = await CreateAsync(admin);
        factory.Transport.Failing = true;

        var response = await admin.PostAsync($"/api/v1/mail/routines/{routine.Id}/send", null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        var history = (await admin.GetFromJsonAsync<MailLogDto[]>("/api/v1/mail/history", Ct))!;
        history.Should().ContainSingle().Which.Should().Match<MailLogDto>(l => !l.Succeeded && l.Error == nameof(IOException));
        var listed = (await admin.GetFromJsonAsync<MailRoutineDto[]>("/api/v1/mail/routines", Ct))!;
        listed.Single().LastError.Should().Be(nameof(IOException));
        listed.Single().LastSentAt.Should().BeNull("nothing left, so nothing is old");
    }

    [Fact]
    public async Task Without_a_mail_server_nothing_is_sent_and_the_administration_is_told()
    {
        await using var factory = new MailFactory(configured: false);
        var admin = await factory.AdminAsync("sans");
        var routine = await CreateAsync(admin);

        (await admin.GetFromJsonAsync<MailInfo>("/api/v1/mail/info", Ct))!.Configured.Should().BeFalse();
        (await PreviewAsync(admin, routine.Id)).Configured.Should().BeFalse();
        (await admin.PostAsync($"/api/v1/mail/routines/{routine.Id}/send", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        factory.Transport.Sent.Should().BeEmpty();
        (await admin.GetFromJsonAsync<MailLogDto[]>("/api/v1/mail/history", Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_scheduled_mail_leaves_once_at_its_time_and_again_at_the_next_one()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("planifie");
        await CreateAsync(admin, frequency: "working-days");
        var scheduler = factory.Services.GetRequiredService<MailScheduler>();

        await scheduler.TickAsync(Ct);
        factory.Transport.Sent.Should().BeEmpty("it is 08:00 and the mail leaves at 09:00");

        factory.Clock.Advance(TimeSpan.FromHours(1));
        await scheduler.TickAsync(Ct);
        await scheduler.TickAsync(Ct);
        factory.Transport.Sent.Should().HaveCount(1, "a send is made once, however often the scheduler looks");

        factory.Clock.Advance(TimeSpan.FromDays(1));
        await scheduler.TickAsync(Ct);
        factory.Transport.Sent.Should().HaveCount(2);
        var history = (await admin.GetFromJsonAsync<MailLogDto[]>("/api/v1/mail/history", Ct))!;
        history.Should().OnlyContain(l => l.Kind == "scheduled" && l.Succeeded);
    }

    [Fact]
    public async Task Sends_missed_while_the_server_was_down_leave_as_one_mail()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("manque");
        await CreateAsync(admin, frequency: "working-days");
        var scheduler = factory.Services.GetRequiredService<MailScheduler>();

        // Thursday 08:00, then the server is stopped until the following Tuesday afternoon: Thursday, Friday and Monday are missed.
        factory.Clock.Advance(TimeSpan.FromDays(5) + TimeSpan.FromHours(7));
        await scheduler.TickAsync(Ct);
        await scheduler.TickAsync(Ct);

        factory.Transport.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task A_failed_scheduled_mail_is_tried_again_after_ten_minutes_and_not_before()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("reessaie");
        await CreateAsync(admin, frequency: "working-days");
        var scheduler = factory.Services.GetRequiredService<MailScheduler>();
        factory.Transport.Failing = true;
        factory.Clock.Advance(TimeSpan.FromHours(1));

        await scheduler.TickAsync(Ct);
        factory.Clock.Advance(TimeSpan.FromMinutes(9));
        await scheduler.TickAsync(Ct);
        factory.Transport.Attempts.Should().Be(1);

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await scheduler.TickAsync(Ct);
        factory.Transport.Attempts.Should().Be(2);

        factory.Transport.Failing = false;
        factory.Clock.Advance(TimeSpan.FromMinutes(19));
        await scheduler.TickAsync(Ct);
        factory.Transport.Sent.Should().BeEmpty("after two failures the next try waits twenty minutes");

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await scheduler.TickAsync(Ct);
        factory.Transport.Sent.Should().HaveCount(1);
        (await admin.GetFromJsonAsync<MailRoutineDto[]>("/api/v1/mail/routines", Ct))!.Single().LastError.Should().BeNull();
    }

    [Fact]
    public async Task A_scheduled_send_is_given_up_after_four_tries_and_tried_again_at_the_next_slot_or_by_hand()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("abandon");
        var routine = await CreateAsync(admin, frequency: "working-days");
        var scheduler = factory.Services.GetRequiredService<MailScheduler>();
        factory.Transport.Failing = true;
        factory.Clock.Advance(TimeSpan.FromHours(1));

        // Tries at 09:00, 09:10, 09:30 and 10:10, then nothing more for that slot, however long the server waits.
        foreach (var wait in new[] { 0, 10, 20, 40, 60, 60, 60 })
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(wait));
            await scheduler.TickAsync(Ct);
        }

        factory.Transport.Attempts.Should().Be(MailRetry.MaxAttempts);
        (await admin.GetFromJsonAsync<MailRoutineDto[]>("/api/v1/mail/routines", Ct))!.Single().RetriesStopped.Should().BeTrue("the administration says nothing more will be tried");

        // A new slot is a fresh start: one more try, which fails again.
        factory.Clock.Advance(TimeSpan.FromDays(1));
        await scheduler.TickAsync(Ct);
        factory.Transport.Attempts.Should().Be(MailRetry.MaxAttempts + 1);

        // And "send now" is always possible.
        factory.Transport.Failing = false;
        (await admin.PostAsync($"/api/v1/mail/routines/{routine.Id}/send", null, Ct)).EnsureSuccessStatusCode();
        factory.Transport.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task Changing_the_time_of_a_routine_that_gave_up_lets_it_try_the_new_time()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("remet");
        var routine = await CreateAsync(admin, frequency: "working-days");
        var scheduler = factory.Services.GetRequiredService<MailScheduler>();
        factory.Transport.Failing = true;
        factory.Clock.Advance(TimeSpan.FromHours(1));
        foreach (var wait in new[] { 0, 10, 20, 40 })
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(wait));
            await scheduler.TickAsync(Ct);
        }

        factory.Transport.Attempts.Should().Be(MailRetry.MaxAttempts);

        // It is 10:10 and 09:00 failed four times. The administrator moves the time to 15:00 and the server answers again.
        factory.Transport.Failing = false;
        (await admin.PutAsJsonAsync($"/api/v1/mail/routines/{routine.Id}", Request(frequency: "working-days", sendTime: "15:00"), Ct)).EnsureSuccessStatusCode();
        (await admin.GetFromJsonAsync<MailRoutineDto[]>("/api/v1/mail/routines", Ct))!.Single().RetriesStopped.Should().BeFalse();
        factory.Clock.Advance(TimeSpan.FromHours(5));
        await scheduler.TickAsync(Ct);

        factory.Transport.Sent.Should().HaveCount(1, "today's 15:00 is a new send, not the failed 09:00");
    }

    [Fact]
    public async Task A_failed_send_now_is_not_one_of_the_four_tries_and_a_successful_one_starts_the_count_again()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("manuel");
        var routine = await CreateAsync(admin, frequency: "working-days");
        var scheduler = factory.Services.GetRequiredService<MailScheduler>();
        factory.Transport.Failing = true;
        factory.Clock.Advance(TimeSpan.FromHours(1));
        foreach (var wait in new[] { 0, 10, 20 })
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(wait));
            await scheduler.TickAsync(Ct);
        }

        // Three scheduled failures. Three failed "send now" must not use up the fourth.
        for (var i = 0; i < 3; i++)
        {
            (await admin.PostAsync($"/api/v1/mail/routines/{routine.Id}/send", null, Ct)).StatusCode.Should().Be(HttpStatusCode.BadGateway);
        }

        factory.Clock.Advance(TimeSpan.FromMinutes(40));
        await scheduler.TickAsync(Ct);
        factory.Transport.Attempts.Should().Be(7, "three scheduled, three by hand, then the fourth scheduled try");
        (await admin.GetFromJsonAsync<MailRoutineDto[]>("/api/v1/mail/routines", Ct))!.Single().RetriesStopped.Should().BeTrue();

        // A mail that leaves by hand clears the failures: the slot, not yet used up, is sent at once.
        factory.Transport.Failing = false;
        (await admin.PostAsync($"/api/v1/mail/routines/{routine.Id}/send", null, Ct)).EnsureSuccessStatusCode();
        (await admin.GetFromJsonAsync<MailRoutineDto[]>("/api/v1/mail/routines", Ct))!.Single().RetriesStopped.Should().BeFalse();
        await scheduler.TickAsync(Ct);
        factory.Transport.Sent.Should().HaveCount(2);
    }

    [Fact]
    public async Task The_history_is_written_even_when_the_request_is_cancelled_once_the_server_has_the_mail()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("annule");
        var routine = await CreateAsync(admin);
        using var cancel = new CancellationTokenSource();
        factory.Transport.AfterSend = cancel.Cancel;

        var outcome = await factory.Services.GetRequiredService<MailDispatcher>().SendAsync(routine.Id, MailKind.Manual, cancel.Token);

        outcome.Should().Be(SendOutcome.Sent);
        (await admin.GetFromJsonAsync<MailLogDto[]>("/api/v1/mail/history", Ct)).Should().ContainSingle().Which.Succeeded.Should().BeTrue();
        (await admin.GetFromJsonAsync<MailRoutineDto[]>("/api/v1/mail/routines", Ct))!.Single().LastSentAt.Should().NotBeNull();
    }

    [Fact]
    public async Task A_day_the_frequency_needs_must_be_given_and_one_it_does_not_need_changes_nothing()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("jours");

        var weekly = await admin.PostAsJsonAsync("/api/v1/mail/routines", Request(frequency: "weekly", weekday: null), Ct);
        var monthly = await admin.PostAsJsonAsync("/api/v1/mail/routines", Request(frequency: "monthly", dayOfMonth: null), Ct);
        weekly.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        monthly.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await weekly.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>(Ct))!.Errors["weekday"].Should().Equal("Required");
        (await monthly.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>(Ct))!.Errors["dayOfMonth"].Should().Equal("Required");

        // A working-day routine ignores them: changing only a weekday it does not use must not skip the send that is due.
        var routine = await CreateAsync(admin, frequency: "working-days");
        var scheduler = factory.Services.GetRequiredService<MailScheduler>();
        factory.Clock.Advance(TimeSpan.FromHours(1));
        (await admin.PutAsJsonAsync($"/api/v1/mail/routines/{routine.Id}", Request(frequency: "working-days", weekday: 5, dayOfMonth: 17), Ct)).EnsureSuccessStatusCode();

        await scheduler.TickAsync(Ct);

        factory.Transport.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task Sending_now_does_not_use_up_the_scheduled_send()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("compte");
        var routine = await CreateAsync(admin, frequency: "working-days");
        var scheduler = factory.Services.GetRequiredService<MailScheduler>();
        factory.Clock.Advance(TimeSpan.FromHours(1));

        (await admin.PostAsync($"/api/v1/mail/routines/{routine.Id}/send", null, Ct)).EnsureSuccessStatusCode();
        await scheduler.TickAsync(Ct);

        factory.Transport.Sent.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_paused_routine_sends_nothing_and_leaving_the_pause_does_not_replay_a_passed_slot()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("pause");
        var routine = await CreateAsync(admin, frequency: "working-days", enabled: false);
        var scheduler = factory.Services.GetRequiredService<MailScheduler>();
        factory.Clock.Advance(TimeSpan.FromHours(3));

        await scheduler.TickAsync(Ct);
        factory.Transport.Sent.Should().BeEmpty();
        routine.NextSend.Should().BeNull();

        (await admin.PutAsJsonAsync($"/api/v1/mail/routines/{routine.Id}", Request(frequency: "working-days", enabled: true), Ct)).EnsureSuccessStatusCode();
        await scheduler.TickAsync(Ct);
        factory.Transport.Sent.Should().BeEmpty("today's 09:00 has passed: the first mail leaves tomorrow");

        factory.Clock.Advance(TimeSpan.FromDays(1));
        await scheduler.TickAsync(Ct);
        factory.Transport.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task The_history_outlives_a_deleted_routine()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("histoire");
        var routine = await CreateAsync(admin);
        (await admin.PostAsync($"/api/v1/mail/routines/{routine.Id}/send", null, Ct)).EnsureSuccessStatusCode();

        (await admin.DeleteAsync($"/api/v1/mail/routines/{routine.Id}", Ct)).EnsureSuccessStatusCode();

        (await admin.GetFromJsonAsync<MailLogDto[]>("/api/v1/mail/history", Ct)).Should().ContainSingle();
        await using var scope = factory.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<AdriaMoDbContext>().MailLogs.CountAsync(Ct)).Should().Be(1);
    }

    [Fact]
    public async Task More_photos_than_the_limit_stay_out_of_the_mail_and_are_counted()
    {
        await using var factory = new MailFactory();
        var admin = await factory.AdminAsync("trop");
        var number = await ConstatApiTests.CreateAsync(admin);
        for (var i = 0; i < 3; i++)
        {
            (await ConstatApiTests.PostPieceAsync(admin, number, TestPhotos.Jpeg(colour: new SkiaSharp.SKColor((byte)(10 + i), 20, 30)))).EnsureSuccessStatusCode();
        }

        var routine = await CreateAsync(admin, body: "{{photosJointes}} jointes, {{photosRestees}} restées");
        var preview = await PreviewAsync(admin, routine.Id);

        preview.Attachments.Should().HaveCount(2, "the factory allows two photos per mail");
        preview.PhotosLeftOut.Should().Be(1);
        preview.Body.Should().Be("2 jointes, 1 restées");
    }

    private static object Request(
        string name = "Point du lundi",
        string to = To,
        string? cc = null,
        string? bcc = null,
        string subject = "Constats du {{date}}",
        string body = "{{nombreOuverts}} constats ouverts.",
        string frequency = "weekly",
        int? weekday = 1,
        int? dayOfMonth = 1,
        string sendTime = "09:00",
        bool enabled = true) =>
        new { name, to, cc, bcc, subject, body, frequency, weekday, dayOfMonth, sendTime, enabled };

    private static async Task<MailRoutineDto> CreateAsync(
        HttpClient admin,
        string to = To,
        string? cc = null,
        string? bcc = null,
        string subject = "Constats du {{date}}",
        string body = "{{nombreOuverts}} constats ouverts.",
        string frequency = "weekly",
        int dayOfMonth = 1,
        bool enabled = true)
    {
        var response = await admin.PostAsJsonAsync("/api/v1/mail/routines", Request(to: to, cc: cc, bcc: bcc, subject: subject, body: body, frequency: frequency, dayOfMonth: dayOfMonth, enabled: enabled), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MailRoutineDto>(Ct))!;
    }

    private static async Task<MailPreview> PreviewAsync(HttpClient admin, int id) =>
        (await (await admin.PostAsync($"/api/v1/mail/routines/{id}/preview", null, Ct)).Content.ReadFromJsonAsync<MailPreview>(Ct))!;

    /// <summary>Takes the mails it is given instead of sending them, and fails on demand as an unreachable server would.</summary>
    private sealed class FakeMailTransport : IMailTransport
    {
        public List<OutgoingMail> Sent { get; } = [];

        public int Attempts { get; private set; }

        public bool Failing { get; set; }

        /// <summary>Something that happens once the server has the mail, such as the request being cancelled.</summary>
        public Action? AfterSend { get; set; }

        public Task SendAsync(OutgoingMail mail, CancellationToken cancellationToken)
        {
            Attempts++;
            if (Failing)
            {
                throw new IOException("unreachable");
            }

            Sent.Add(mail);
            AfterSend?.Invoke();
            return Task.CompletedTask;
        }
    }

    /// <summary>Thursday 3 December 2026, 08:00 in Paris, a mail server set up, two photos per mail.</summary>
    private sealed class MailFactory(bool configured = true) : AdriaMoFactory
    {
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 3, 7, 0, 0, TimeSpan.Zero));

        public FakeMailTransport Transport { get; } = new();

        protected override IDictionary<string, string?> Settings => configured
            ? new Dictionary<string, string?>
            {
                ["Mail:Host"] = "smtp.exemple.test",
                ["Mail:From"] = "asso@exemple.test",
                ["Mail:PublicUrl"] = "https://exemple.test/constats",
                ["Mail:MaxPhotos"] = "2",
            }
            : new Dictionary<string, string?>();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton<IMailTransport>(Transport);
            });
        }
    }
}
