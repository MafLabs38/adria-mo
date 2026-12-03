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

    /// <summary>The petitions have sent as many mails as they may this hour.</summary>
    Busy,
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

        if (!PetitionRules.IsOpenForSignatures(petition.Status))
        {
            return SignOutcome.Closed;
        }

        if (!mailer.IsAvailable)
        {
            return SignOutcome.MailUnavailable;
        }

        var now = time.GetUtcNow();
        await PetitionRetention.ForgetExpiredAsync(db, now, options.Value.PendingDays, cancellationToken);
        var signature = await db.PetitionSignatures.FirstOrDefaultAsync(s => s.PetitionId == petitionId && s.Email == check.Email, cancellationToken);
        if (signature is not null && !PetitionRules.MaySendAgain(signature.ConfirmationSentAt, now))
        {
            return SignOutcome.Accepted;
        }

        if (!mailer.TryReserve())
        {
            return SignOutcome.Busy;
        }

        try
        {
            await SendAsync(petition, signature, check, now, cancellationToken);
            return SignOutcome.Accepted;
        }
        catch (DbUpdateException)
        {
            // The same person asked twice at once: the other request made the signature. Any other database failure goes on.
            if (await AlreadyThereAsync(petitionId, check.Email, cancellationToken))
            {
                return SignOutcome.Accepted;
            }

            throw;
        }
        catch (Exception exception) when (IsMailFailure(exception, cancellationToken))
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

        // A link too old is a link already forgotten: the purge of what nobody confirmed runs first.
        var now = time.GetUtcNow();
        await PetitionRetention.ForgetExpiredAsync(db, now, options.Value.PendingDays, cancellationToken);
        var hash = PetitionToken.Hash(token.Trim());
        var signature = await db.PetitionSignatures.FirstOrDefaultAsync(s => s.ConfirmTokenHash == hash, cancellationToken);
        if (signature is null)
        {
            return (ConfirmOutcome.Unknown, null);
        }

        var petition = await db.Petitions.FirstAsync(p => p.Id == signature.PetitionId, cancellationToken);
        if (signature.ConfirmedAt is not null)
        {
            return (ConfirmOutcome.Confirmed, await AlreadyConfirmedAsync(petition, signature, cancellationToken));
        }

        if (!PetitionRules.IsOpenForSignatures(petition.Status))
        {
            return (ConfirmOutcome.Closed, null);
        }

        signature.ConfirmedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        queue.Request();
        return (ConfirmOutcome.Confirmed, Confirmed(petition, signature, await TrySendReceiptAsync(petition, signature, cancellationToken)));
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

    private async Task SendAsync(Petition petition, PetitionSignature? existing, SignatureCheck check, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (existing is { ConfirmedAt: not null })
        {
            await mailer.SendAlreadySignedAsync(petition, existing, cancellationToken);
            existing.ConfirmationSentAt = now;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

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
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The link is used again: the same answer, and the receipt is sent again if it never left.</summary>
    private async Task<ConfirmedDto> AlreadyConfirmedAsync(Petition petition, PetitionSignature signature, CancellationToken cancellationToken)
    {
        var receiptSent = signature.ReceiptSentAt is not null || await TrySendReceiptAsync(petition, signature, cancellationToken);
        return Confirmed(petition, signature, receiptSent);
    }

    /// <summary>Makes a link to withdraw and sends the receipt that carries it; only the fingerprint of the link is kept.</summary>
    private async Task<bool> TrySendReceiptAsync(Petition petition, PetitionSignature signature, CancellationToken cancellationToken)
    {
        var withdrawToken = PetitionToken.Create();
        var hash = PetitionToken.Hash(withdrawToken);
        // Two requests can arrive together (a mail's link scanner opens the link as the person does): the one that marks the receipt
        // as sent sends it, so the receipt in the inbox carries the link that works. The mark is taken before the mail leaves, and
        // given back if it does not.
        var now = time.GetUtcNow();
        var claimed = await db.PetitionSignatures
            .Where(s => s.Id == signature.Id && s.ReceiptSentAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.WithdrawTokenHash, hash).SetProperty(s => s.ReceiptSentAt, now), cancellationToken);
        if (claimed == 0)
        {
            return true;
        }

        if (!mailer.TryReserve())
        {
            await GiveBackAsync(signature.Id, cancellationToken);
            return false;
        }

        try
        {
            await mailer.SendReceiptAsync(petition, signature, withdrawToken, cancellationToken);
            return true;
        }
        catch (Exception exception) when (IsMailFailure(exception, cancellationToken))
        {
            // The signature counts; the receipt did not leave. The page says so, and the link, used again, tries again.
            LogMailFailed(logger, exception.GetType().Name);
            await GiveBackAsync(signature.Id, cancellationToken);
            return false;
        }
    }

    private Task GiveBackAsync(int signatureId, CancellationToken cancellationToken) =>
        db.PetitionSignatures.Where(s => s.Id == signatureId).ExecuteUpdateAsync(set => set.SetProperty(s => s.ReceiptSentAt, (DateTimeOffset?)null), cancellationToken);

    private async Task<bool> AlreadyThereAsync(int petitionId, string? email, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        return await db.PetitionSignatures.AnyAsync(s => s.PetitionId == petitionId && s.Email == email, cancellationToken);
    }

    /// <summary>Any failure of the transport is a mail that did not leave (an unknown recipient, a refused login, a lost connection).</summary>
    private static bool IsMailFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested;

    private static ConfirmedDto Confirmed(Petition petition, PetitionSignature signature, bool receiptSent) => new(
        petition.Title, signature.FirstName, signature.LastName, signature.Reference, signature.ConfirmedAt!.Value, receiptSent);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A petition mail did not leave ({Kind}).")]
    private static partial void LogMailFailed(ILogger logger, string kind);
}
