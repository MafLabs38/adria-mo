using System.Globalization;
using AdriaMo.Api.Data;
using AdriaMo.Api.Mails;
using AdriaMo.Api.Settings;
using AdriaMo.Core.Chat;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Chat;

/// <summary>
/// Wakes up every minute and writes to the administrators who asked for it when messages have waited unread for the delay they chose
/// (spec §15). The mail says how many messages and from whom, never what they say, and a run of unread messages gives one mail.
/// </summary>
/// <param name="services">The root services.</param>
/// <param name="transport">Takes the mail out of the back end.</param>
/// <param name="mail">The mail settings.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class ChatNotifier(
    IServiceProvider services,
    IMailTransport transport,
    IOptions<MailOptions> mail,
    TimeProvider time,
    ILogger<ChatNotifier> logger) : BackgroundService
{
    /// <summary>The time between two looks at the unread messages.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromMinutes(1);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period, time);
        do
        {
            await TickAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Looks once: sends the reminders that are due.</summary>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>When every due reminder has been tried.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failed look, or an address the server refuses, must never stop the others: the next look tries again.")]
    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        var settings = mail.Value;
        if (!settings.IsConfigured)
        {
            return;
        }

        try
        {
            string[] ids;
            await using (var scope = services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AdriaMoDbContext>();
                ids = await db.ChatMembers.AsNoTracking()
                    .Where(m => m.ReminderMinutes != null && m.ReminderEmail != null)
                    .Select(m => m.UserId)
                    .ToArrayAsync(cancellationToken);
            }

            foreach (var id in ids)
            {
                try
                {
                    // One scope per administrator: a failure on one row must not follow the next into the same context.
                    await using var scope = services.CreateAsyncScope();
                    await RemindAsync(scope.ServiceProvider.GetRequiredService<AdriaMoDbContext>(), settings, id, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    LogReminderFailed(logger, exception);
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogTickFailed(logger, exception);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Whatever the mail server answers, the failure is kept to be shown, and nothing else stops.")]
    private async Task RemindAsync(AdriaMoDbContext db, MailOptions settings, string userId, CancellationToken cancellationToken)
    {
        var member = await db.ChatMembers.FirstOrDefaultAsync(m => m.UserId == userId, cancellationToken);
        if (member is not { ReminderMinutes: { } minutes, ReminderEmail: { } address })
        {
            return;
        }

        var unread = await (from m in db.ChatMessages.AsNoTracking()
                            join u in db.Users on m.AuthorId equals u.Id
                            where m.Id > member.LastReadMessageId && m.AuthorId != member.UserId
                            select new { m.CreatedAt, u.UserName }).ToListAsync(cancellationToken);
        if (unread.Count == 0)
        {
            return;
        }

        var now = time.GetUtcNow();
        if (!ChatRules.ReminderDue(unread.Min(m => m.CreatedAt), member.LastRemindedAt, now, minutes))
        {
            return;
        }

        // The try is counted before the mail leaves: if the database cannot keep it, nothing is sent, and a mail that does not
        // leave is not tried again for the same run of unread messages (a refused address would be tried every minute).
        member.LastRemindedAt = now;
        member.ReminderError = null;
        await db.SaveChangesAsync(cancellationToken);
        var authors = unread.Select(m => m.UserName ?? "").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        try
        {
            await transport.SendAsync(Compose(settings, address, unread.Count, authors, minutes), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            member.ReminderError = exception.Message.Length > ChatRules.ReminderErrorMaxLength ? exception.Message[..ChatRules.ReminderErrorMaxLength] : exception.Message;
            await db.SaveChangesAsync(cancellationToken);
            LogReminderFailed(logger, exception);
        }
    }

    /// <summary>Writes the reminder.</summary>
    /// <param name="settings">The mail settings.</param>
    /// <param name="to">The address of the administrator.</param>
    /// <param name="count">How many messages wait.</param>
    /// <param name="authors">Who wrote them.</param>
    /// <param name="delayMinutes">The delay the administrator chose.</param>
    /// <returns>The mail.</returns>
    internal static OutgoingMail Compose(MailOptions settings, string to, int count, IReadOnlyList<string> authors, int delayMinutes)
    {
        var one = count == 1;
        var waiting = one ? "1 message vous attend" : string.Create(CultureInfo.InvariantCulture, $"{count} messages vous attendent");
        var link = settings.AdminBaseUrl is { } admin ? $"\nPour les lire : {admin}/#/messagerie\n" : "\nOuvrez l’administration d’Adria MO, page « Messagerie », pour les lire.\n";
        var delay = DelayText(delayMinutes);
        var body = $"""
            Bonjour,

            {waiting} dans la messagerie des administrateurs d’Adria MO, de la part de {string.Join(", ", authors)}.
            {link}
            Vous recevez ce mail parce que vous avez demandé un rappel quand des messages restent sans lecture pendant {delay}.
            Vous pouvez le désactiver dans la page « Messagerie ».
            """;
        return new OutgoingMail(settings.From!, settings.FromName, [to], [], [], one ? "Adria MO : un message vous attend" : "Adria MO : des messages vous attendent", body, []);
    }

    private static string DelayText(int minutes)
    {
        if (minutes < 60)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{minutes} minutes");
        }

        var hours = minutes / 60;
        return string.Create(CultureInfo.InvariantCulture, $"{hours} heure") + (hours > 1 ? "s" : "");
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The messaging notifier could not look at the unread messages; it tries again in a minute.")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "A reminder of the messaging could not be sent; it is not tried again for the same unread messages.")]
    private static partial void LogReminderFailed(ILogger logger, Exception exception);
}
