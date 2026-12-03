using System.Globalization;
using AdriaMo.Api.Accounts;
using AdriaMo.Api.Data;
using AdriaMo.Api.Settings;
using AdriaMo.Core.Mails;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Mails;

/// <summary>The planned mails to the landlord, in the administration (spec §9).</summary>
internal static class MailEndpoints
{
    /// <summary>How many entries of the history the administration gets.</summary>
    public const int HistoryLength = 50;

    private const string TimeFormat = "HH:mm";

    /// <summary>Maps <c>/mail/*</c>.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <returns>The group, for chaining.</returns>
    public static RouteGroupBuilder MapMail(this RouteGroupBuilder api)
    {
        var mail = api.MapGroup("/mail").RequireAuthorization(AccountsSetup.EditorPolicy);
        mail.MapGet("/info", Info);
        mail.MapGet("/routines", ListAsync);
        mail.MapPost("/routines", CreateAsync);
        mail.MapPut("/routines/{id:int}", UpdateAsync);
        mail.MapDelete("/routines/{id:int}", DeleteAsync);
        mail.MapPost("/routines/{id:int}/preview", PreviewAsync);
        mail.MapPost("/routines/{id:int}/send", SendNowAsync);
        mail.MapGet("/history", HistoryAsync);
        return api;
    }

    private static Ok<MailInfo> Info(IOptions<MailOptions> options)
    {
        var mail = options.Value;
        return TypedResults.Ok(new MailInfo(mail.IsConfigured, mail.From, mail.PublicBaseUrl is not null, MailText.Placeholders, MailRoutineRules.MaxAddresses));
    }

    private static async Task<Ok<MailRoutineDto[]>> ListAsync(AdriaMoDbContext db, IOptions<BuildingOptions> building, TimeProvider time, CancellationToken cancellationToken)
    {
        var routines = await db.MailRoutines.AsNoTracking().OrderBy(r => r.Name).ThenBy(r => r.Id).ToListAsync(cancellationToken);
        var localNow = LocalNow(building, time);
        return TypedResults.Ok(routines.Select(r => ToDto(r, localNow)).ToArray());
    }

    private static async Task<Results<Created<MailRoutineDto>, ValidationProblem>> CreateAsync(
        MailRoutineRequest request,
        AdriaMoDbContext db,
        IOptions<BuildingOptions> building,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var (schedule, check) = Validate(request);
        if (check.Errors.Count > 0)
        {
            return TypedResults.ValidationProblem(check.Errors);
        }

        var now = time.GetUtcNow();
        var routine = new MailRoutine { Name = request.Name!.Trim(), To = "", Subject = "", Body = "", CreatedAt = now, UpdatedAt = now };
        Apply(routine, request, schedule, check);
        // No send for a slot that has already passed: the first mail leaves at the next one.
        var localNow = LocalNow(building, time);
        routine.LastSlot = schedule.LatestSlot(localNow);
        db.MailRoutines.Add(routine);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/mail/routines/{routine.Id}", ToDto(routine, localNow));
    }

    private static async Task<Results<Ok<MailRoutineDto>, NotFound, ValidationProblem>> UpdateAsync(
        int id,
        MailRoutineRequest request,
        AdriaMoDbContext db,
        IOptions<BuildingOptions> building,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var (schedule, check) = Validate(request);
        if (check.Errors.Count > 0)
        {
            return TypedResults.ValidationProblem(check.Errors);
        }

        var routine = await db.MailRoutines.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (routine is null)
        {
            return TypedResults.NotFound();
        }

        var localNow = LocalNow(building, time);
        var rescheduled = routine.Schedule != schedule || (request.Enabled && !routine.Enabled);
        Apply(routine, request, schedule, check);
        routine.UpdatedAt = time.GetUtcNow();
        if (rescheduled)
        {
            // A new schedule, or a routine taken out of its pause, does not replay a slot that has already passed.
            routine.LastSlot = schedule.LatestSlot(localNow);
            routine.FailedSlot = null;
            routine.FailedAttempts = 0;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToDto(routine, localNow));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteAsync(int id, AdriaMoDbContext db, CancellationToken cancellationToken)
    {
        var routine = await db.MailRoutines.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (routine is null)
        {
            return TypedResults.NotFound();
        }

        db.MailRoutines.Remove(routine);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<MailPreview>, NotFound>> PreviewAsync(
        int id,
        AdriaMoDbContext db,
        MailComposer composer,
        IOptions<MailOptions> options,
        CancellationToken cancellationToken)
    {
        var routine = await db.MailRoutines.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (routine is null)
        {
            return TypedResults.NotFound();
        }

        var draft = await composer.ComposeAsync(db, routine, cancellationToken);
        var mail = draft.Mail;
        return TypedResults.Ok(new MailPreview(
            options.Value.IsConfigured,
            mail.From,
            mail.FromName,
            mail.To,
            mail.Cc,
            mail.Bcc,
            mail.Subject,
            mail.Body,
            [.. mail.Attachments.Select(a => a.FileName)],
            draft.ConstatIds,
            draft.PhotosLeftOut));
    }

    private static async Task<Results<Ok<MailSent>, NotFound, Conflict<string>, ProblemHttpResult>> SendNowAsync(
        int id,
        MailDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var outcome = await dispatcher.SendAsync(id, MailKind.Manual, cancellationToken);
        return outcome switch
        {
            SendOutcome.Sent => TypedResults.Ok(new MailSent(true)),
            SendOutcome.NotFound => TypedResults.NotFound(),
            SendOutcome.NotConfigured => TypedResults.Conflict("NotConfigured"),
            _ => TypedResults.Problem("The mail could not be sent; the history says why.", statusCode: StatusCodes.Status502BadGateway),
        };
    }

    private static async Task<Ok<MailLogDto[]>> HistoryAsync(AdriaMoDbContext db, CancellationToken cancellationToken)
    {
        var logs = await db.MailLogs.AsNoTracking().OrderByDescending(l => l.At).ThenByDescending(l => l.Id).Take(HistoryLength).ToListAsync(cancellationToken);
        return TypedResults.Ok(logs
            .Select(l => new MailLogDto(
                l.Id,
                l.RoutineName,
                l.At,
                l.Kind == MailKind.Scheduled ? "scheduled" : "manual",
                l.Succeeded,
                l.Error,
                l.Subject,
                l.Recipients,
                l.Photos,
                [.. l.ConstatIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(n => int.Parse(n, CultureInfo.InvariantCulture))]))
            .ToArray());
    }

    private static (MailSchedule Schedule, RoutineCheck Check) Validate(MailRoutineRequest request)
    {
        var frequencyKnown = MailFrequencyKey.TryParse(request.Frequency, out var frequency);
        var timeKnown = TimeOnly.TryParseExact(request.SendTime, TimeFormat, CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var sendTime);
        var weekday = (DayOfWeek)(request.Weekday ?? (int)DayOfWeek.Monday);
        var raw = new MailSchedule(frequency, weekday, request.DayOfMonth ?? 1, timeKnown ? sendTime : new TimeOnly(9, 0));
        var check = MailRoutineRules.Check(request.Name, request.To, request.Cc, request.Bcc, request.Subject, request.Body, raw);
        var errors = new Dictionary<string, string[]>(check.Errors);
        if (!frequencyKnown)
        {
            errors["frequency"] = ["Unknown"];
        }

        if (!timeKnown)
        {
            errors["sendTime"] = ["Invalid"];
        }

        // A field the frequency uses must be given: a missing day is not Monday or the 1st.
        if (frequencyKnown && frequency == MailFrequency.Weekly && request.Weekday is null)
        {
            errors["weekday"] = ["Required"];
        }

        if (frequencyKnown && frequency == MailFrequency.Monthly && request.DayOfMonth is null)
        {
            errors["dayOfMonth"] = ["Required"];
        }

        return (raw.Normalized(), check with { Errors = errors });
    }

    private static void Apply(MailRoutine routine, MailRoutineRequest request, MailSchedule schedule, RoutineCheck check)
    {
        routine.Name = request.Name!.Trim();
        routine.To = string.Join('\n', check.To);
        routine.Cc = string.Join('\n', check.Cc);
        routine.Bcc = string.Join('\n', check.Bcc);
        routine.Subject = request.Subject!.Trim();
        routine.Body = request.Body!.Trim();
        routine.Frequency = schedule.Frequency;
        routine.Weekday = schedule.Weekday;
        routine.DayOfMonth = schedule.DayOfMonth;
        routine.SendTime = schedule.SendTime;
        routine.Enabled = request.Enabled;
    }

    private static DateTime LocalNow(IOptions<BuildingOptions> building, TimeProvider time) =>
        TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(building.Value.TimeZone)).DateTime;

    private static MailRoutineDto ToDto(MailRoutine routine, DateTime localNow) => new(
        routine.Id,
        routine.Name,
        routine.To,
        routine.Cc,
        routine.Bcc,
        routine.Subject,
        routine.Body,
        MailFrequencyKey.Of(routine.Frequency),
        (int)routine.Weekday,
        routine.DayOfMonth,
        routine.SendTime.ToString(TimeFormat, CultureInfo.InvariantCulture),
        routine.Enabled,
        routine.Enabled ? routine.Schedule.NextSend(localNow)?.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture) : null,
        routine.LastSentAt,
        routine.LastAttemptAt,
        routine.LastError,
        MailRetry.IsExhausted(routine.FailedSlot, routine.FailedAttempts, routine.Schedule.LatestSlot(localNow)));
}

/// <summary>A routine as the administrator types it. Addresses are lists separated by commas, spaces or lines.</summary>
/// <param name="Name">The name.</param>
/// <param name="To">The To addresses.</param>
/// <param name="Cc">The Cc addresses.</param>
/// <param name="Bcc">The Bcc addresses.</param>
/// <param name="Subject">The subject template.</param>
/// <param name="Body">The body template.</param>
/// <param name="Frequency">The key of the frequency: <c>working-days</c>, <c>weekly</c> or <c>monthly</c>.</param>
/// <param name="Weekday">The day of the week of a weekly routine, 0 (Sunday) to 6.</param>
/// <param name="DayOfMonth">The day of the month of a monthly routine, 1 to 28.</param>
/// <param name="SendTime">The local time, <c>HH:mm</c>.</param>
/// <param name="Enabled">Whether it leaves.</param>
internal sealed record MailRoutineRequest(
    string? Name,
    string? To,
    string? Cc,
    string? Bcc,
    string? Subject,
    string? Body,
    string? Frequency,
    int? Weekday,
    int? DayOfMonth,
    string? SendTime,
    bool Enabled = true);

/// <summary>A routine in the administration.</summary>
/// <param name="Id">The identifier.</param>
/// <param name="Name">The name.</param>
/// <param name="To">The To addresses, one per line.</param>
/// <param name="Cc">The Cc addresses.</param>
/// <param name="Bcc">The Bcc addresses.</param>
/// <param name="Subject">The subject template.</param>
/// <param name="Body">The body template.</param>
/// <param name="Frequency">The key of the frequency.</param>
/// <param name="Weekday">The day of the week, 0 (Sunday) to 6.</param>
/// <param name="DayOfMonth">The day of the month.</param>
/// <param name="SendTime">The local time, <c>HH:mm</c>.</param>
/// <param name="Enabled">Whether it leaves.</param>
/// <param name="NextSend">The local date and time of the next send (<c>yyyy-MM-ddTHH:mm</c>), or <c>null</c> for a paused routine.</param>
/// <param name="LastSentAt">When a mail last left.</param>
/// <param name="LastAttemptAt">When a send was last tried.</param>
/// <param name="LastError">What the last attempt failed with, or <c>null</c>.</param>
/// <param name="RetriesStopped">Whether the scheduled send that is due has used its tries: nothing more is tried until the next slot, but "send now" works.</param>
internal sealed record MailRoutineDto(
    int Id,
    string Name,
    string To,
    string Cc,
    string Bcc,
    string Subject,
    string Body,
    string Frequency,
    int Weekday,
    int DayOfMonth,
    string SendTime,
    bool Enabled,
    string? NextSend,
    DateTimeOffset? LastSentAt,
    DateTimeOffset? LastAttemptAt,
    string? LastError,
    bool RetriesStopped);

/// <summary>What the administration needs to know about the mails of this server.</summary>
/// <param name="Configured">Whether mails can leave.</param>
/// <param name="From">The sender address.</param>
/// <param name="HasPublicLink">Whether the mails carry links to the public page.</param>
/// <param name="Placeholders">The variables a template may use.</param>
/// <param name="MaxAddresses">The most addresses in one field.</param>
internal sealed record MailInfo(bool Configured, string? From, bool HasPublicLink, IReadOnlyList<string> Placeholders, int MaxAddresses);

/// <summary>The mail a routine would send now.</summary>
/// <param name="Configured">Whether it could leave.</param>
/// <param name="From">The sender address.</param>
/// <param name="FromName">The name next to it.</param>
/// <param name="To">The To addresses.</param>
/// <param name="Cc">The Cc addresses.</param>
/// <param name="Bcc">The Bcc addresses.</param>
/// <param name="Subject">The subject.</param>
/// <param name="Body">The text.</param>
/// <param name="Attachments">The names of the photos attached.</param>
/// <param name="ConstatIds">The numbers of the constats it speaks of.</param>
/// <param name="PhotosLeftOut">The new photos that did not fit.</param>
internal sealed record MailPreview(
    bool Configured,
    string From,
    string? FromName,
    IReadOnlyList<string> To,
    IReadOnlyList<string> Cc,
    IReadOnlyList<string> Bcc,
    string Subject,
    string Body,
    IReadOnlyList<string> Attachments,
    IReadOnlyList<int> ConstatIds,
    int PhotosLeftOut);

/// <summary>The answer to "send now".</summary>
/// <param name="Sent">Always true: a failure is another answer.</param>
internal sealed record MailSent(bool Sent);

/// <summary>An entry of the history.</summary>
/// <param name="Id">The identifier.</param>
/// <param name="RoutineName">The name of the routine.</param>
/// <param name="At">When it was tried.</param>
/// <param name="Kind"><c>scheduled</c> or <c>manual</c>.</param>
/// <param name="Succeeded">Whether the mail left.</param>
/// <param name="Error">The kind of error of a failure.</param>
/// <param name="Subject">The subject as sent.</param>
/// <param name="Recipients">The number of recipients.</param>
/// <param name="Photos">The number of photos attached.</param>
/// <param name="ConstatIds">The numbers of the constats the mail spoke of.</param>
internal sealed record MailLogDto(
    int Id,
    string RoutineName,
    DateTimeOffset At,
    string Kind,
    bool Succeeded,
    string? Error,
    string Subject,
    int Recipients,
    int Photos,
    IReadOnlyList<int> ConstatIds);
