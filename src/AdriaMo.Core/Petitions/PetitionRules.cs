using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AdriaMo.Core.Mails;

namespace AdriaMo.Core.Petitions;

/// <summary>Where a petition is in its life: written, collecting signatures, or over.</summary>
public enum PetitionStatus
{
    /// <summary>Being written: not public, the text may change.</summary>
    Draft = 0,

    /// <summary>Public and collecting signatures: the text is frozen.</summary>
    Open = 1,

    /// <summary>Over: still public, no new signature.</summary>
    Closed = 2,
}

/// <summary>The problems of a petition or a signature as typed, by field.</summary>
/// <param name="Errors">The error codes by field; empty when it is accepted.</param>
public sealed record PetitionCheck(IReadOnlyDictionary<string, string[]> Errors);

/// <summary>A signature as it is kept once cleaned.</summary>
/// <param name="Errors">The error codes by field; empty when it is accepted.</param>
/// <param name="FirstName">The first name, cleaned.</param>
/// <param name="LastName">The last name, cleaned.</param>
/// <param name="Email">The address, lower-cased, or <c>null</c> when none was given.</param>
/// <param name="Place">Where the signer lives in the building ("cage B, 3ᵉ"), or <c>null</c>.</param>
public sealed record SignatureCheck(IReadOnlyDictionary<string, string[]> Errors, string FirstName, string LastName, string? Email, string? Place);

/// <summary>One confirmed signature, as the list and its fingerprint see it.</summary>
/// <param name="Reference">The reference the signer holds.</param>
/// <param name="FirstName">The first name.</param>
/// <param name="LastName">The last name.</param>
/// <param name="At">When the signature was confirmed (or entered, for a paper one).</param>
/// <param name="OnPaper">Whether it was collected on paper.</param>
public sealed record SignedLine(string Reference, string FirstName, string LastName, DateTimeOffset At, bool OnPaper);

/// <summary>
/// What a petition must hold and what proves it (spec §14): the checks of a petition and of a signature, and the fingerprints
/// that show the text signed and the list handed over have not changed.
/// </summary>
public static partial class PetitionRules
{
    /// <summary>The longest title, in characters.</summary>
    public const int TitleMaxLength = 120;

    /// <summary>The longest text, in characters.</summary>
    public const int TextMaxLength = 6000;

    /// <summary>The longest first or last name, in characters.</summary>
    public const int NameMaxLength = 80;

    /// <summary>The longest place ("cage B, 3ᵉ étage"), in characters.</summary>
    public const int PlaceMaxLength = 60;

    /// <summary>The longest address, in characters.</summary>
    public const int EmailMaxLength = 254;

    /// <summary>How long a signer waits before another mail leaves for the same signature (a signer who presses twice, or a
    /// robot, must not make a flood of mails).</summary>
    public static readonly TimeSpan ResendDelay = TimeSpan.FromMinutes(2);

    /// <summary>Checks a petition.</summary>
    /// <param name="title">The title.</param>
    /// <param name="text">The text.</param>
    /// <returns>The problems by field.</returns>
    public static PetitionCheck CheckPetition(string? title, string? text)
    {
        var errors = new Dictionary<string, string[]>();
        CheckLength(errors, "title", title, TitleMaxLength);
        CheckLength(errors, "text", text, TextMaxLength);
        return new PetitionCheck(errors);
    }

    /// <summary>Checks and cleans a signature.</summary>
    /// <param name="firstName">The first name as typed.</param>
    /// <param name="lastName">The last name as typed.</param>
    /// <param name="email">The address as typed.</param>
    /// <param name="place">The place as typed, which may be empty.</param>
    /// <param name="emailRequired">Whether an address is needed: a signature given on the web has one to confirm, one collected on
    /// paper has none.</param>
    /// <returns>The problems by field and the cleaned values.</returns>
    public static SignatureCheck CheckSignature(string? firstName, string? lastName, string? email, string? place, bool emailRequired)
    {
        var errors = new Dictionary<string, string[]>();
        var first = Clean(firstName);
        var last = Clean(lastName);
        CheckName(errors, "firstName", first);
        CheckName(errors, "lastName", last);

        var cleanPlace = Clean(place);
        if (cleanPlace.Length > PlaceMaxLength)
        {
            errors["place"] = ["TooLong"];
        }

        var address = (email ?? "").Trim();
        string? normalEmail = null;
        if (address.Length == 0)
        {
            if (emailRequired)
            {
                errors["email"] = ["Required"];
            }
        }
        else
        {
            var (valid, invalid) = MailText.ParseAddresses(address);
            if (address.Length > EmailMaxLength || valid.Count != 1 || invalid.Count > 0)
            {
                errors["email"] = ["Invalid"];
            }
            else
            {
                normalEmail = valid[0];
            }
        }

        return new SignatureCheck(errors, first, last, normalEmail, cleanPlace.Length == 0 ? null : cleanPlace);
    }

    /// <summary>The fingerprint of the text a petition asks people to sign: SHA-256 of the title and the text, line endings and
    /// outer spaces left out, as lower-case hexadecimal.</summary>
    /// <param name="title">The title.</param>
    /// <param name="text">The text.</param>
    /// <returns>The fingerprint (64 characters).</returns>
    public static string TextFingerprint(string title, string text)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(text);
        return Sha256Hex($"{NormalizeLines(title)}\n\n{NormalizeLines(text)}");
    }

    /// <summary>The fingerprint of the list handed over: the fingerprint of the text and every signature, in the order of the
    /// references. A name added, removed or changed after the list was printed gives another one.</summary>
    /// <param name="textFingerprint">The fingerprint of the text signed.</param>
    /// <param name="lines">The confirmed signatures.</param>
    /// <returns>The fingerprint (64 characters).</returns>
    public static string ListFingerprint(string textFingerprint, IEnumerable<SignedLine> lines)
    {
        ArgumentNullException.ThrowIfNull(textFingerprint);
        ArgumentNullException.ThrowIfNull(lines);
        var rows = lines
            .OrderBy(l => l.Reference, StringComparer.Ordinal)
            .Select(l => string.Create(CultureInfo.InvariantCulture, $"{l.Reference}|{l.FirstName}|{l.LastName}|{l.At.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}|{(l.OnPaper ? "paper" : "web")}"));
        return Sha256Hex(textFingerprint + "\n" + string.Join('\n', rows));
    }

    /// <summary>The reference a signer holds: the petition and the signature, like <c>P1-0042</c>.</summary>
    /// <param name="petitionId">The petition.</param>
    /// <param name="signatureId">The signature.</param>
    /// <returns>The reference.</returns>
    public static string Reference(int petitionId, int signatureId) =>
        string.Create(CultureInfo.InvariantCulture, $"P{petitionId}-{signatureId:D4}");

    /// <summary>Whether a mail may leave again for a signature whose last mail left at a given time.</summary>
    /// <param name="lastSent">When its last mail left, or <c>null</c> when none has.</param>
    /// <param name="now">The instant now.</param>
    /// <returns>Whether it may.</returns>
    public static bool MaySendAgain(DateTimeOffset? lastSent, DateTimeOffset now) => lastSent is not { } sent || now - sent >= ResendDelay;

    /// <summary>Whether a signature that nobody confirmed is forgotten: its link, the last one sent, is too old.</summary>
    /// <param name="linkSentAt">When its confirmation link last left, or, if none did, when the signature was asked.</param>
    /// <param name="now">The instant now.</param>
    /// <param name="pendingDays">How many days a link works.</param>
    /// <returns>Whether it is forgotten.</returns>
    public static bool IsExpired(DateTimeOffset linkSentAt, DateTimeOffset now, int pendingDays) => linkSentAt < ExpiryLimit(now, pendingDays);

    /// <summary>The instant before which an unconfirmed signature, by the date of its link, is forgotten.</summary>
    /// <param name="now">The instant now.</param>
    /// <param name="pendingDays">How many days a link works.</param>
    /// <returns>The limit.</returns>
    public static DateTimeOffset ExpiryLimit(DateTimeOffset now, int pendingDays) => now - TimeSpan.FromDays(pendingDays);

    /// <summary>Whether a petition takes signatures and confirmations: only an open one does.</summary>
    /// <param name="status">Where the petition is.</param>
    /// <returns>Whether it does.</returns>
    public static bool IsOpenForSignatures(PetitionStatus status) => status == PetitionStatus.Open;

    /// <summary>Whether the petition moves from one status to another: written, then open, then over.</summary>
    /// <param name="from">The status now.</param>
    /// <param name="to">The status wanted.</param>
    /// <returns>Whether it may.</returns>
    public static bool CanMove(PetitionStatus from, PetitionStatus to) =>
        (from, to) is (PetitionStatus.Draft, PetitionStatus.Open) or (PetitionStatus.Open, PetitionStatus.Closed);

    private static void CheckLength(Dictionary<string, string[]> errors, string field, string? value, int maxLength)
    {
        var trimmed = (value ?? "").Trim();
        if (trimmed.Length == 0)
        {
            errors[field] = ["Required"];
        }
        else if (trimmed.Length > maxLength)
        {
            errors[field] = ["TooLong"];
        }
    }

    private static void CheckName(Dictionary<string, string[]> errors, string field, string name)
    {
        if (name.Length == 0)
        {
            errors[field] = ["Required"];
        }
        else if (name.Length > NameMaxLength)
        {
            errors[field] = ["TooLong"];
        }
        else if (name.Any(char.IsDigit) || LooksLikeALink(name))
        {
            // A name with a digit, an address or a link is a robot's, or a mistake the signer wants to see: the name is written
            // into a mail from the building's sender, where a link would be clickable.
            errors[field] = ["Invalid"];
        }
    }

    private static bool LooksLikeALink(string name) =>
        name.Contains('@', StringComparison.Ordinal)
        || name.Contains('/', StringComparison.Ordinal)
        || name.Contains('\\', StringComparison.Ordinal)
        || name.Contains("http", StringComparison.OrdinalIgnoreCase)
        || name.Contains("www", StringComparison.OrdinalIgnoreCase)
        || DomainLike().IsMatch(name);

    [GeneratedRegex(@"\p{L}\.\p{L}{2,}")]
    private static partial Regex DomainLike();

    private static string Clean(string? text)
    {
        var parts = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }

    private static string NormalizeLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

/// <summary>A petition as the publication sees it: what it says and how many people signed.</summary>
/// <param name="Id">Its number.</param>
/// <param name="Title">Its title.</param>
/// <param name="Text">Its text.</param>
/// <param name="Fingerprint">The fingerprint of the title and the text, set when it opened.</param>
/// <param name="Status">Where it is.</param>
/// <param name="Signatures">How many signatures are confirmed.</param>
/// <param name="OpenedAt">When it opened, or <c>null</c> while it is a draft.</param>
/// <param name="ClosedAt">When it closed, or <c>null</c>.</param>
public sealed record PetitionState(
    int Id,
    string Title,
    string Text,
    string Fingerprint,
    PetitionStatus Status,
    int Signatures,
    DateTimeOffset? OpenedAt,
    DateTimeOffset? ClosedAt);
