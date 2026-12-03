using AdriaMo.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AdriaMo.Api.Mails;

/// <summary>Wakes up every half minute and sends the mail of each routine whose time has come (spec §9).</summary>
/// <param name="services">The root services.</param>
/// <param name="dispatcher">The sender.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class MailScheduler(IServiceProvider services, MailDispatcher dispatcher, TimeProvider time, ILogger<MailScheduler> logger)
    : BackgroundService
{
    /// <summary>The time between two looks at the routines.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(30);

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

    /// <summary>Looks at the routines once: sends those that are due.</summary>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>When every due mail has been tried.</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A failed look must never stop the scheduler: the next one, half a minute later, tries again.")]
    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        if (!dispatcher.IsConfigured)
        {
            return;
        }

        try
        {
            int[] ids;
            await using (var scope = services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AdriaMoDbContext>();
                ids = await db.MailRoutines.AsNoTracking().Where(r => r.Enabled).Select(r => r.Id).ToArrayAsync(cancellationToken);
            }

            foreach (var id in ids)
            {
                await dispatcher.SendAsync(id, MailKind.Scheduled, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogTickFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The mail scheduler could not look at the routines; it tries again in half a minute.")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);
}
