using AdriaMo.Api.Data;
using AdriaMo.Api.Photos;
using AdriaMo.Api.Settings;
using AdriaMo.Core.Mails;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Mails;

/// <summary>A mail written from a routine and the constats of the moment, and what it speaks of.</summary>
/// <param name="Mail">The mail.</param>
/// <param name="ConstatIds">The numbers of the constats it speaks of.</param>
/// <param name="PhotosLeftOut">The new photos that did not fit under the limits.</param>
internal sealed record MailDraft(OutgoingMail Mail, IReadOnlyList<int> ConstatIds, int PhotosLeftOut);

/// <summary>
/// Writes the mail of a routine (spec §9). The preview and the send both come from here: what the administrator sees is what leaves.
/// </summary>
/// <param name="mail">The mail settings.</param>
/// <param name="building">The building settings.</param>
/// <param name="photos">The photo files.</param>
/// <param name="time">The clock.</param>
internal sealed class MailComposer(IOptions<MailOptions> mail, IOptions<BuildingOptions> building, PhotoIntake photos, TimeProvider time)
{
    /// <summary>Writes the mail of a routine, with what is new since its last send.</summary>
    /// <param name="db">The database.</param>
    /// <param name="routine">The routine.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>The mail and what it speaks of.</returns>
    public async Task<MailDraft> ComposeAsync(AdriaMoDbContext db, MailRoutine routine, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(routine);
        var settings = mail.Value;
        var constats = await db.Constats.AsNoTracking().Include(c => c.Pieces).ToListAsync(cancellationToken);
        var digest = MailDigest.Build(
            constats,
            new DigestRequest(
                routine.LastSentAt,
                time.GetUtcNow(),
                building.Value.TimeZone,
                settings.PublicUrl,
                settings.MaxPhotos,
                settings.MaxPhotoMegabytes * 1024L * 1024L,
                photo => SizeOf(photos.DerivedPath(photo.PublishedFileName))));

        var attachments = digest.Attachments
            .Select(photo => new MailAttachment(photo.PublishedFileName, photos.DerivedPath(photo.PublishedFileName)!))
            .ToArray();
        var outgoing = new OutgoingMail(
            settings.From ?? "",
            settings.FromName,
            Split(routine.To),
            Split(routine.Cc),
            Split(routine.Bcc),
            MailText.SingleLine(MailText.Render(routine.Subject, digest.Values)),
            MailText.Render(routine.Body, digest.Values),
            attachments);
        return new MailDraft(outgoing, digest.ConstatIds, int.Parse(digest.Values["photosRestees"], System.Globalization.CultureInfo.InvariantCulture));
    }

    private static long? SizeOf(string? path) => path is not null && File.Exists(path) ? new FileInfo(path).Length : null;

    private static string[] Split(string addresses) => addresses.Split('\n', StringSplitOptions.RemoveEmptyEntries);
}
