using System.Globalization;
using AdriaMo.Api.Data;
using AdriaMo.Api.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Mails;

/// <summary>How a send ended.</summary>
internal enum SendOutcome
{
    /// <summary>The mail left.</summary>
    Sent,

    /// <summary>The routine does not exist (any more).</summary>
    NotFound,

    /// <summary>Mails are not set up on this server.</summary>
    NotConfigured,

    /// <summary>The server refused or could not be reached; the attempt is in the history.</summary>
    Failed,

    /// <summary>A scheduled send that was not due after all (already made, paused, or waiting for a retry).</summary>
    NotDue,
}

/// <summary>
/// Sends the mail of a routine and keeps its history (spec §9). One send at a time, so a scheduled send and a "send now" never
/// leave the same photos twice.
/// </summary>
/// <param name="services">The root services.</param>
/// <param name="composer">The writer of the mails.</param>
/// <param name="transport">The way out.</param>
/// <param name="mail">The mail settings.</param>
/// <param name="building">The building settings.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class MailDispatcher(
    IServiceProvider services,
    MailComposer composer,
    IMailTransport transport,
    IOptions<MailOptions> mail,
    IOptions<BuildingOptions> building,
    TimeProvider time,
    ILogger<MailDispatcher> logger) : IDisposable
{
    /// <summary>How many times a scheduled send is tried: a revoked password must not become hundreds of failed logins a day.</summary>
    public const int MaxAttempts = 4;

    /// <summary>The first wait after a failure: a day is not lost for a network hiccup. Each failure doubles it, up to <see cref="LongestRetryDelay"/>.</summary>
    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMinutes(10);

    /// <summary>The longest wait between two tries of the same scheduled send.</summary>
    public static readonly TimeSpan LongestRetryDelay = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    /// <summary>Whether mails can be sent on this server.</summary>
    public bool IsConfigured => mail.Value.IsConfigured;

    /// <summary>Sends the mail of a routine.</summary>
    /// <param name="routineId">The routine.</param>
    /// <param name="kind">Whether the schedule or an administrator asks; a scheduled send is made only if it is due.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>How it ended.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Whatever goes wrong with the server or a file is recorded in the history and retried; it must never stop the back end.")]
    public async Task<SendOutcome> SendAsync(int routineId, MailKind kind, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return SendOutcome.NotConfigured;
        }

        await _oneAtATime.WaitAsync(cancellationToken);
        try
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AdriaMoDbContext>();
            var routine = await db.MailRoutines.FirstOrDefaultAsync(r => r.Id == routineId, cancellationToken);
            if (routine is null)
            {
                return SendOutcome.NotFound;
            }

            var now = time.GetUtcNow();
            var localNow = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(building.Value.TimeZone)).DateTime;
            if (kind == MailKind.Scheduled && !IsDue(routine, now, localNow))
            {
                return SendOutcome.NotDue;
            }

            MailDraft? draft = null;
            string? error = null;
            try
            {
                draft = await composer.ComposeAsync(db, routine, cancellationToken);
                await transport.SendAsync(draft.Mail, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                error = exception.GetType().Name;
                LogFailed(logger, exception, routine.Id);
            }

            Record(db, routine, kind, now, localNow, draft, error);
            // Not with the token of the request: once the server has the mail, the history and the slot must be written even if the
            // browser has gone, or the next scheduled send would leave the same photos again.
            await db.SaveChangesAsync(CancellationToken.None);
            return error is null ? SendOutcome.Sent : SendOutcome.Failed;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _oneAtATime.Dispose();

    /// <summary>The wait before the try that follows <paramref name="failures"/> failures: 10, 20, 40 minutes, then an hour at most.</summary>
    /// <param name="failures">How many times the send has failed.</param>
    /// <returns>The wait.</returns>
    public static TimeSpan RetryDelayAfter(int failures) =>
        TimeSpan.FromTicks(Math.Min(FirstRetryDelay.Ticks << Math.Clamp(failures - 1, 0, 20), LongestRetryDelay.Ticks));

    private static bool IsDue(MailRoutine routine, DateTimeOffset now, DateTime localNow)
    {
        if (!routine.Enabled || !routine.Schedule.IsDue(localNow, routine.LastSlot))
        {
            return false;
        }

        if (routine.FailedSlot != routine.Schedule.LatestSlot(localNow) || routine.FailedAttempts == 0)
        {
            return true;
        }

        return routine.FailedAttempts < MaxAttempts
            && (routine.LastAttemptAt is not { } attempt || now - attempt >= RetryDelayAfter(routine.FailedAttempts));
    }

    private static void Record(AdriaMoDbContext db, MailRoutine routine, MailKind kind, DateTimeOffset now, DateTime localNow, MailDraft? draft, string? error)
    {
        routine.LastAttemptAt = now;
        routine.LastError = error;
        var slot = routine.Schedule.LatestSlot(localNow);
        if (error is null)
        {
            routine.LastSentAt = now;
            routine.FailedSlot = null;
            routine.FailedAttempts = 0;
            if (kind == MailKind.Scheduled)
            {
                routine.LastSlot = slot;
            }
        }
        else if (kind == MailKind.Scheduled)
        {
            routine.FailedAttempts = routine.FailedSlot == slot ? routine.FailedAttempts + 1 : 1;
            routine.FailedSlot = slot;
        }

        var sent = draft?.Mail;
        db.MailLogs.Add(new MailLog
        {
            RoutineId = routine.Id,
            RoutineName = routine.Name,
            At = now,
            Kind = kind,
            Succeeded = error is null,
            Error = error,
            Subject = sent?.Subject ?? "",
            Recipients = sent is null ? 0 : sent.To.Count + sent.Cc.Count + sent.Bcc.Count,
            Photos = sent?.Attachments.Count ?? 0,
            ConstatIds = string.Join(',', draft?.ConstatIds.Select(id => id.ToString(CultureInfo.InvariantCulture)) ?? []),
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The mail of routine {RoutineId} could not be sent; it is tried again later.")]
    private static partial void LogFailed(ILogger logger, Exception exception, int routineId);
}
