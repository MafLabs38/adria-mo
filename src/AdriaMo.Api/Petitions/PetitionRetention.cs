using AdriaMo.Api.Data;
using AdriaMo.Core.Petitions;
using Microsoft.EntityFrameworkCore;

namespace AdriaMo.Api.Petitions;

/// <summary>Forgets what is kept for nothing (spec §14.4): a name and an address nobody confirmed.</summary>
internal static class PetitionRetention
{
    /// <summary>Deletes the web signatures nobody confirmed whose last link is older than the delay. It runs when a signer asks,
    /// when a link is opened, and when an administrator opens the petitions: there is no background job.</summary>
    /// <param name="db">The database.</param>
    /// <param name="now">The instant now.</param>
    /// <param name="pendingDays">How many days a link works.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>When it is done.</returns>
    public static Task ForgetExpiredAsync(AdriaMoDbContext db, DateTimeOffset now, int pendingDays, CancellationToken cancellationToken)
    {
        var limit = PetitionRules.ExpiryLimit(now, pendingDays);
        return db.PetitionSignatures
            .Where(s => s.ConfirmedAt == null && s.Source == SignatureSource.Web && (s.ConfirmationSentAt ?? s.CreatedAt) < limit)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
