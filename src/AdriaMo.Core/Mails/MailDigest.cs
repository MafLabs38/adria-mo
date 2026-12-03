using System.Globalization;
using System.Text;
using AdriaMo.Core.Constats;

namespace AdriaMo.Core.Mails;

/// <summary>What the digest of a mail is built from.</summary>
/// <param name="Since">The instant of the previous send, or <c>null</c> for a routine that never sent: everything is then new.</param>
/// <param name="Now">The instant of the send.</param>
/// <param name="TimeZone">The IANA time zone of the building: the day of the mail and the age of the constats.</param>
/// <param name="PublicUrl">The address of the public page, without a trailing slash, or <c>null</c> when it is not configured.</param>
/// <param name="MaxPhotos">The most photos a mail carries.</param>
/// <param name="MaxPhotoBytes">The most bytes of photos a mail carries.</param>
/// <param name="SizeOf">The size of the file of a photo, or <c>null</c> when the file is missing (the photo is then left out silently).</param>
public sealed record DigestRequest(
    DateTimeOffset? Since,
    DateTimeOffset Now,
    string TimeZone,
    string? PublicUrl,
    int MaxPhotos,
    long MaxPhotoBytes,
    Func<PiecePhoto, long?> SizeOf);

/// <summary>A photo to attach, and the name the recipient sees.</summary>
/// <param name="Photo">The photo: its published copy is attached, never the original.</param>
/// <param name="FileName">The name of the file in the mail: <c>constat-12-3.jpg</c>, the third photo of constat 12.</param>
public sealed record DigestAttachment(PiecePhoto Photo, string FileName);

/// <summary>The content of a mail, ready for the template.</summary>
/// <param name="Values">The value of each variable of <see cref="MailText.Placeholders"/>.</param>
/// <param name="ConstatIds">The numbers of the constats the mail speaks of, in ascending order.</param>
/// <param name="Attachments">The photos to attach, oldest first: the published copies, never the originals (they carry the position).</param>
/// <param name="PhotosLeftOut">The new photos that did not fit under the limits.</param>
public sealed record DigestContent(
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyList<int> ConstatIds,
    IReadOnlyList<DigestAttachment> Attachments,
    int PhotosLeftOut);

/// <summary>Builds what a mail says from the constats (spec §9): what is new since the last send, what is still open, the photos to attach.</summary>
public static class MailDigest
{
    private const string None = "(aucun)";

    /// <summary>Builds the content. Constats the administrator keeps private are not in it.</summary>
    /// <param name="constats">All the constats, with their pieces.</param>
    /// <param name="request">What to build from.</param>
    /// <returns>The content.</returns>
    public static DigestContent Build(IEnumerable<Constat> constats, DigestRequest request)
    {
        ArgumentNullException.ThrowIfNull(constats);
        ArgumentNullException.ThrowIfNull(request);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZone);
        var today = LocalDay(request.Now, zone);
        var shared = constats.Where(c => c.IsPublic).OrderBy(c => c.Id).ToList();

        var fresh = shared.Where(c => request.Since is not { } since || c.CreatedAt > since).ToList();
        var open = shared
            .Where(c => c.Status is not (ConstatStatus.Resolved or ConstatStatus.Closed))
            .OrderBy(c => c.FirstObservedAt)
            .ThenBy(c => c.Id)
            .ToList();
        var (attached, left, photoOwners) = PickPhotos(shared, request);

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["date"] = MailText.LongDate(today),
            ["nouveauxConstats"] = Lines(fresh, c => Describe(c, request.PublicUrl, suffix: null)),
            ["nombreNouveaux"] = Count(fresh.Count),
            ["constatsOuverts"] = Lines(open, c => Describe(c, request.PublicUrl, MailText.OpenSince(Math.Max(0, today.DayNumber - LocalDay(c.FirstObservedAt, zone).DayNumber)))),
            ["nombreOuverts"] = Count(open.Count),
            ["photosJointes"] = Count(attached.Count),
            ["photosRestees"] = Count(left),
            ["lienPublic"] = request.PublicUrl ?? "",
        };
        var ids = fresh.Concat(open).Select(c => c.Id).Concat(photoOwners).Distinct().Order().ToArray();
        return new DigestContent(values, ids, attached, left);
    }

    /// <summary>
    /// The new photos that fit: the most recent first, so that what is left out is the oldest (the page of each constat still has
    /// it); they are then put back in order of date.
    /// </summary>
    private static (List<DigestAttachment> Attached, int Left, List<int> Owners) PickPhotos(List<Constat> constats, DigestRequest request)
    {
        var candidates = constats
            .SelectMany(c => c.Pieces
                .Where(p => p.Photo is not null)
                .OrderBy(p => p.ObservedAt)
                .ThenBy(p => p.Id)
                .Select((piece, index) => (Constat: c, Piece: piece, Number: index + 1)))
            .Where(x => request.Since is not { } since || x.Piece.AddedAt > since)
            .OrderByDescending(x => x.Piece.AddedAt)
            .ThenByDescending(x => x.Piece.Id);

        var picked = new List<(Constat Constat, Piece Piece, int Number)>();
        var left = 0;
        long bytes = 0;
        foreach (var candidate in candidates)
        {
            if (request.SizeOf(candidate.Piece.Photo!) is not { } size)
            {
                continue;
            }

            if (picked.Count < request.MaxPhotos && bytes + size <= request.MaxPhotoBytes)
            {
                picked.Add(candidate);
                bytes += size;
            }
            else
            {
                left++;
            }
        }

        picked.Reverse();
        var attached = picked
            .Select(x => new DigestAttachment(x.Piece.Photo!, "constat-" + Count(x.Constat.Id) + "-" + Count(x.Number) + Path.GetExtension(x.Piece.Photo!.PublishedFileName)))
            .ToList();
        return (attached, left, [.. picked.Select(x => x.Constat.Id)]);
    }

    private static string Lines(List<Constat> constats, Func<Constat, string> describe) =>
        constats.Count == 0 ? None : string.Join('\n', constats.Select(describe));

    private static string Describe(Constat constat, string? publicUrl, string? suffix)
    {
        var text = new StringBuilder();
        text.Append("- n° ").Append(Count(constat.Id)).Append(" : ").Append(constat.Title);
        if (!string.IsNullOrWhiteSpace(constat.Location))
        {
            text.Append(" (").Append(constat.Location).Append(')');
        }

        if (suffix is not null)
        {
            text.Append(", ").Append(suffix);
        }

        if (publicUrl is not null)
        {
            text.Append("\n  ").Append(publicUrl).Append("/constat/?n=").Append(Count(constat.Id));
        }

        return text.ToString();
    }

    private static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);

    private static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
}
