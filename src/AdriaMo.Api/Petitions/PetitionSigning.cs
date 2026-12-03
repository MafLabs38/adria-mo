using AdriaMo.Api.Data;
using AdriaMo.Api.Publishing;
using AdriaMo.Api.Settings;
using AdriaMo.Core.Petitions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Petitions;

/// <summary>What came of a request to sign.</summary>
internal enum SignOutcome
{
    /// <summary>Taken: a mail is on its way, or this person already has the mail they need.</summary>
    Accepted,

    /// <summary>No such petition, or it is not public yet.</summary>
    NotFound,

    /// <summary>The petition is over.</summary>
    Closed,

    /// <summary>No mail can leave: no server is set up.</summary>
    MailUnavailable,

    /// <summary>The mail server did not take the mail.</summary>
    MailFailed,
}

/// <summary>What came of the use of a confirmation link.</summary>
internal enum ConfirmOutcome
{
    /// <summary>The signature counts.</summary>
    Confirmed,

    /// <summary>The link is unknown, used up or too old.</summary>
    Unknown,

    /// <summary>The petition is over: it takes no more signatures.</summary>
    Closed,
}

/// <summary>
/// The life of a web signature (spec §14): asked on the public page, confirmed by the link of a mail, withdrawn by the link of
/// the receipt. The rules that keep it honest are here: one signature per address, a mail not repeated at once, a signature nobody
/// confirms forgotten, a withdrawal that erases.
/// </summary>
/// <param name="db">The database.</param>
/// <param name="mailer">The mails.</param>
/// <param name="queue">Asks for a publication, since the count changes.</param>
/// <param name="options">The settings.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The log.</param>
internal sealed partial class PetitionSigning(
    AdriaMoDbContext db,
    PetitionMailer mailer,
    PublishQueue queue,
    IOptions<PetitionOptions> options,
    TimeProvider time,
    ILogger<PetitionSigning> logger)
{
    /// <summary>How long a signer waits before another mail leaves for the same signature.</summary>
    public static readonly TimeSpan ResendDelay = TimeSpan.FromMinutes(2);

    /// <summary>Takes a request to sign.</summary>
    /// <param name="petitionId">The petition.</param>
    /// <param name="check">The signature, checked and cleaned, with an address.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>What came of it.</returns>
    public async Task<SignOutcome> RequestAsync(int petitionId, SignatureCheck check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        var petition = await db.Petitions.FirstOrDefaultAsync(p => p.Id == petitionId && p.Status != PetitionStatus.Draft, cancellationToken);
        if (petition is null)
        {
            return SignOutcome.NotFound;
        }

        if (petition.Status == PetitionStatus.Closed)
        {
            return SignOutcome.Closed;
        }

        if (!mailer.IsAvailable)
        {
            return SignOutcome.MailUnavailable;
        }

        var now = time.GetUtcNow();
        await ForgetExpiredAsync(now, cancellationToken);
        var signature = await db.PetitionSignatures.FirstOrDefaultAsync(s => s.PetitionId == petitionId && s.Email == check.Email, cancellationToken);
        try
        {
            if (signature is not null && !WaitedLongEnough(signature, now))
            {
                return SignOutcome.Accepted;
            }

            if (signature is { ConfirmedAt: not null })
            {
                await mailer.SendAlreadySignedAsync(petition, signature, cancellationToken);
                signature.ConfirmationSentAt = now;
            }
            else
            {
                await AskAsync(petition, signature, check, now, cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
            return SignOutcome.Accepted;
        }
        catch (DbUpdateException)
        {
            // The same person asked twice at once: the other request made the signature.
            return SignOutcome.Accepted;
        }
        catch (Exception exception) when (IsMailFailure(exception))
        {
            LogMailFailed(logger, exception.GetType().Name);
            return SignOutcome.MailFailed;
        }
    }

    /// <summary>Confirms a signature by the secret of its link.</summary>
    /// <param name="token">The secret.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>What came of it, and the signature when it counts.</returns>
    public async Task<(ConfirmOutcome Outcome, ConfirmedDto? Confirmed)> ConfirmAsync(string? token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return (ConfirmOutcome.Unknown, null);
        }

        var hash = PetitionToken.Hash(token.Trim());
        var signature = await db.PetitionSignatures.FirstOrDefaultAsync(s => s.ConfirmTokenHash == hash, cancellationToken);
        if (signature is null)
        {
            return (ConfirmOutcome.Unknown, null);
        }

        var petition = await db.Petitions.FirstAsync(p => p.Id == signature.PetitionId, cancellationToken);
        if (signature.ConfirmedAt is not null)
        {
            // The link is used twice (a double click, a mail program that opened it): the same answer, and no second mail.
            return (ConfirmOutcome.Confirmed, Confirmed(petition, signature, receiptSent: true));
        }

        var now = time.GetUtcNow();
        if (signature.CreatedAt < now - TimeSpan.FromDays(options.Value.PendingDays))
        {
            db.PetitionSignatures.Remove(signature);
            await db.SaveChangesAsync(cancellationToken);
            return (ConfirmOutcome.Unknown, null);
        }

        if (petition.Status != PetitionStatus.Open)
        {
            return (ConfirmOutcome.Closed, null);
        }

        var withdrawToken = PetitionToken.Create();
        signature.ConfirmedAt = now;
        signature.WithdrawTokenHash = PetitionToken.Hash(withdrawToken);
        await db.SaveChangesAsync(cancellationToken);
        queue.Request();
        return (ConfirmOutcome.Confirmed, Confirmed(petition, signature, await TrySendReceiptAsync(petition, signature, withdrawToken, cancellationToken)));
    }

    /// <summary>Withdraws a signature by the secret of its link, and erases it.</summary>
    /// <param name="token">The secret.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>The title of the petition, or <c>null</c> when the link is unknown.</returns>
    public async Task<string?> WithdrawAsync(string? token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var hash = PetitionToken.Hash(token.Trim());
        var signature = await db.PetitionSignatures.FirstOrDefaultAsync(s => s.WithdrawTokenHash == hash, cancellationToken);
        if (signature is null)
        {
            return null;
        }

        var title = await db.Petitions.Where(p => p.Id == signature.PetitionId).Select(p => p.Title).FirstAsync(cancellationToken);
        // The name and the address are erased, not hidden: the right to withdraw is a right to be forgotten.
        db.PetitionSignatures.Remove(signature);
        await db.SaveChangesAsync(cancellationToken);
        queue.Request();
        return title;
    }

    private async Task AskAsync(
        Petition petition, PetitionSignature? existing, SignatureCheck check, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var signature = existing;
        if (signature is null)
        {
            signature = new PetitionSignature
            {
                PetitionId = petition.Id,
                FirstName = check.FirstName,
                LastName = check.LastName,
                Source = SignatureSource.Web,
                CreatedAt = now,
            };
            db.PetitionSignatures.Add(signature);
        }

        // The signer may have corrected a typo: the new spelling is the one that will be confirmed.
        var token = PetitionToken.Create();
        signature.FirstName = check.FirstName;
        signature.LastName = check.LastName;
        signature.Email = check.Email;
        signature.Place = check.Place;
        signature.ConfirmTokenHash = PetitionToken.Hash(token);
        await db.SaveChangesAsync(cancellationToken);

        await mailer.SendConfirmationAsync(petition, signature, token, cancellationToken);
        signature.ConfirmationSentAt = now;
    }

    private async Task<bool> TrySendReceiptAsync(Petition petition, PetitionSignature signature, string withdrawToken, CancellationToken cancellationToken)
    {
        try
        {
            await mailer.SendReceiptAsync(petition, signature, withdrawToken, cancellationToken);
            return true;
        }
        catch (Exception exception) when (IsMailFailure(exception))
        {
            // The signature counts; the receipt did not leave. The page says so, and an administrator can help.
            LogMailFailed(logger, exception.GetType().Name);
            return false;
        }
    }

    private static bool WaitedLongEnough(PetitionSignature signature, DateTimeOffset now) =>
        signature.ConfirmationSentAt is not { } sent || now - sent >= ResendDelay;

    private static bool IsMailFailure(Exception exception) =>
        exception is IOException or InvalidOperationException or TimeoutException or System.Net.Sockets.SocketException
            or MailKit.ProtocolException or MailKit.ServiceNotConnectedException or MailKit.ServiceNotAuthenticatedException;

    private static ConfirmedDto Confirmed(Petition petition, PetitionSignature signature, bool receiptSent) => new(
        petition.Title, signature.FirstName, signature.LastName, signature.Reference, signature.ConfirmedAt!.Value, receiptSent);

    private Task ForgetExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        // A signature nobody confirmed is a name and an address kept for nothing.
        var limit = now - TimeSpan.FromDays(options.Value.PendingDays);
        return db.PetitionSignatures
            .Where(s => s.ConfirmedAt == null && s.Source == SignatureSource.Web && s.CreatedAt < limit)
            .ExecuteDeleteAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A petition mail did not leave ({Kind}).")]
    private static partial void LogMailFailed(ILogger logger, string kind);
}
