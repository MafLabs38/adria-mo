using System.ComponentModel.DataAnnotations;

namespace AdriaMo.Api.Settings;

/// <summary>Where the back end keeps its files (<c>ADRIAMO__STORAGE__*</c>).</summary>
internal sealed class StorageOptions
{
    /// <summary>The section name.</summary>
    public const string Section = "Storage";

    /// <summary>The file of the database, in the data folder.</summary>
    public const string DatabaseFile = "adria-mo.db";

    /// <summary>The folder of the keys that sign the session cookies, in the data folder.</summary>
    public const string KeysFolder = "keys";

    /// <summary>The private folder: the database and the photos, originals included. A volume, never published.</summary>
    [Required]
    public string DataFolder { get; set; } = "";

    /// <summary>The folder the public snapshot is written to (spec §10.2): what the static server or the CDN serves.</summary>
    [Required]
    public string PublishFolder { get; set; } = "";
}

/// <summary>The building (<c>ADRIAMO__BUILDING__*</c>).</summary>
internal sealed class BuildingOptions
{
    /// <summary>The section name.</summary>
    public const string Section = "Building";

    /// <summary>The IANA time zone of the building: the local time of undated EXIF data and the calendar of "ouvert depuis".</summary>
    [Required]
    public string TimeZone { get; set; } = "Europe/Paris";
}

/// <summary>The accounts (<c>ADRIAMO__AUTH__*</c>, <c>ADRIAMO__BOOTSTRAP__*</c>).</summary>
internal sealed class AuthOptions
{
    /// <summary>The section name.</summary>
    public const string Section = "Auth";

    /// <summary>Login attempts per minute from one address.</summary>
    [Range(1, 1000)]
    public int LoginAttemptsPerMinute { get; set; } = 10;

    /// <summary>The user name of the super-admin created at first start, when there is none.</summary>
    public string? BootstrapUserName { get; set; }

    /// <summary>The file holding that super-admin's password (a mounted secret).</summary>
    public string? BootstrapPasswordFile { get; set; }
}

/// <summary>The publication of the public snapshot (<c>ADRIAMO__PUBLISH__*</c>).</summary>
internal sealed class PublishOptions
{
    /// <summary>The section name.</summary>
    public const string Section = "Publish";

    /// <summary>How long changes are gathered before one publication (spec §10.2).</summary>
    [Range(typeof(TimeSpan), "00:00:00", "01:00:00")]
    public TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>The network in front of the back end (<c>ADRIAMO__NETWORK__*</c>).</summary>
internal sealed class NetworkOptions
{
    /// <summary>The section name.</summary>
    public const string Section = "Network";

    /// <summary>
    /// Whether the back end is reachable only through one reverse proxy, whose <c>X-Forwarded-For</c> gives the client's address
    /// (the limit of login attempts is per address). Off by default: the header is then ignored.
    /// </summary>
    public bool BehindProxy { get; set; }
}

/// <summary>The mails to the landlord (<c>ADRIAMO__MAIL__*</c>, spec §9). Nothing is sent until a host and a sender are set.</summary>
internal sealed class MailOptions
{
    /// <summary>The section name.</summary>
    public const string Section = "Mail";

    /// <summary>The value of <see cref="Security"/> for a mail catcher in a sandbox: no encryption.</summary>
    public const string NoSecurity = "None";

    /// <summary>The value of <see cref="Security"/> for a real server: TLS from the start on port 465, STARTTLS otherwise.</summary>
    public const string StartTls = "StartTls";

    /// <summary>The SMTP server, or <c>null</c> when mails are not set up.</summary>
    public string? Host { get; set; }

    /// <summary>The port of the SMTP server (587 STARTTLS, 465 TLS).</summary>
    [Range(1, 65535)]
    public int Port { get; set; } = 587;

    /// <summary><see cref="StartTls"/> (the default) or <see cref="NoSecurity"/>, for a sandbox only.</summary>
    [RegularExpression("^(StartTls|None)$")]
    public string Security { get; set; } = StartTls;

    /// <summary>The login on the SMTP server, or <c>null</c> for a server that takes none.</summary>
    public string? UserName { get; set; }

    /// <summary>The file holding the password of that login (a mounted secret, read at each send).</summary>
    public string? PasswordFile { get; set; }

    /// <summary>The address mails are sent from: the administrator's own, as the mails go out in their name.</summary>
    public string? From { get; set; }

    /// <summary>The name shown next to that address, or <c>null</c>.</summary>
    public string? FromName { get; set; }

    /// <summary>The address of the public page (no trailing slash): the links to the constats in the mails. Blank for no link.</summary>
    public string? PublicUrl { get; set; }

    /// <summary><see cref="PublicUrl"/>, or <c>null</c> when it is blank (an unset variable of a compose file gives an empty text).</summary>
    public string? PublicBaseUrl => string.IsNullOrWhiteSpace(PublicUrl) ? null : PublicUrl.Trim();

    /// <summary>The address of the administration (no trailing slash): the link of the reminder mails of the messaging. Blank for no link.</summary>
    public string? AdminUrl { get; set; }

    /// <summary><see cref="AdminUrl"/>, or <c>null</c> when it is blank.</summary>
    public string? AdminBaseUrl => string.IsNullOrWhiteSpace(AdminUrl) ? null : AdminUrl.Trim();

    /// <summary>The most photos one mail carries.</summary>
    [Range(0, 50)]
    public int MaxPhotos { get; set; } = 10;

    /// <summary>The most megabytes of photos one mail carries (mail servers refuse about 25).</summary>
    [Range(1, 25)]
    public int MaxPhotoMegabytes { get; set; } = 15;

    /// <summary>Whether mails can be sent.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(From);
}

/// <summary>The petitions (<c>ADRIAMO__PETITIONS__*</c>).</summary>
internal sealed class PetitionOptions
{
    /// <summary>The section name.</summary>
    public const string Section = "Petitions";

    /// <summary>
    /// The address of the public site when it is not served from the same address as the back end (the CDN of spec §10.3): the
    /// only other origin allowed to sign. Empty when they share an address, which is the case of the sandbox.
    /// </summary>
    public string? PublicOrigin { get; set; }

    /// <summary><see cref="PublicOrigin"/>, or <c>null</c> when it is blank.</summary>
    public string? PublicOriginOrNull => string.IsNullOrWhiteSpace(PublicOrigin) ? null : PublicOrigin.Trim();

    /// <summary>Signatures asked per minute from one address.</summary>
    [System.ComponentModel.DataAnnotations.Range(1, 1000)]
    public int SignaturesPerMinute { get; set; } = 10;

    /// <summary>
    /// The most mails the petitions send in one hour, whoever asks: the sender's address is also the one of the mails to the
    /// landlord, and its reputation must not depend on strangers. Past it, signing says to try later.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Range(1, 10000)]
    public int MailsPerHour { get; set; } = 200;

    /// <summary>How many days a signature waits for its confirmation before it is forgotten.</summary>
    [System.ComponentModel.DataAnnotations.Range(1, 60)]
    public int PendingDays { get; set; } = 7;
}

/// <summary>
/// The video room of the administrators (<c>ADRIAMO__VISIO__*</c>, spec §16). Two browsers on the same network find each other with
/// nothing set; over the Internet they need a STUN server, and behind some boxes a relay (TURN, such as coturn).
/// </summary>
internal sealed class VisioOptions
{
    /// <summary>The section name.</summary>
    public const string Section = "Visio";

    /// <summary>The STUN servers, as <c>stun:host:port</c> addresses separated by commas or spaces; empty for none.</summary>
    public string? StunUrls { get; set; }

    /// <summary>The TURN relays, <c>turn:host:port</c> or <c>turns:host:port</c> addresses separated by commas or spaces; empty for none.</summary>
    public string? TurnUrls { get; set; }

    /// <summary>
    /// The file holding the secret shared with the relay (coturn's <c>static-auth-secret</c>, a mounted secret read at each request):
    /// each administrator is given a credential that expires after a few hours, never the secret itself.
    /// </summary>
    public string? TurnSecretFile { get; set; }

    /// <summary>The STUN addresses, one by one.</summary>
    /// <returns>The addresses.</returns>
    public IReadOnlyList<string> Stun() => Split(StunUrls);

    /// <summary>The TURN addresses, one by one.</summary>
    /// <returns>The addresses.</returns>
    public IReadOnlyList<string> Turn() => Split(TurnUrls);

    private static string[] Split(string? text) =>
        (text ?? "").Split([',', ' ', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

