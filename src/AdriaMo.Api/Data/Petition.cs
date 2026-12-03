using AdriaMo.Core.Petitions;

namespace AdriaMo.Api.Data;

/// <summary>How a signature reached the list.</summary>
internal enum SignatureSource
{
    /// <summary>Signed on the public page and confirmed by the link of a mail.</summary>
    Web = 0,

    /// <summary>Collected on a sheet of paper and entered by an administrator.</summary>
    Paper = 1,
}

/// <summary>A petition (spec §14): a text the residents are asked to sign.</summary>
internal sealed class Petition
{
    /// <summary>The identifier.</summary>
    public int Id { get; set; }

    /// <summary>The title.</summary>
    public required string Title { get; set; }

    /// <summary>The text; frozen once the petition is open.</summary>
    public required string Text { get; set; }

    /// <summary>Where it is.</summary>
    public PetitionStatus Status { get; set; }

    /// <summary>The fingerprint of the title and the text, set when it opens; empty while it is a draft.</summary>
    public string Fingerprint { get; set; } = "";

    /// <summary>When it was written.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When it opened, or <c>null</c>.</summary>
    public DateTimeOffset? OpenedAt { get; set; }

    /// <summary>When it closed, or <c>null</c>.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Its signatures, confirmed or not.</summary>
    public List<PetitionSignature> Signatures { get; } = [];
}

/// <summary>A signature of a petition: kept only while the signer has not withdrawn it, and erased when they do.</summary>
internal sealed class PetitionSignature
{
    /// <summary>The identifier, from which the reference is made.</summary>
    public int Id { get; set; }

    /// <summary>The petition.</summary>
    public int PetitionId { get; set; }

    /// <summary>The first name.</summary>
    public required string FirstName { get; set; }

    /// <summary>The last name.</summary>
    public required string LastName { get; set; }

    /// <summary>The address of a web signature, lower-cased; <c>null</c> for a paper one.</summary>
    public string? Email { get; set; }

    /// <summary>Where the signer lives in the building, or <c>null</c>.</summary>
    public string? Place { get; set; }

    /// <summary>How it reached the list.</summary>
    public SignatureSource Source { get; set; }

    /// <summary>When the signer asked, or when an administrator entered the paper signature.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the link of the mail was used; <c>null</c> while it is waiting. A paper signature is confirmed when entered.</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>The fingerprint of the token in the confirmation link; the token itself is never kept.</summary>
    public string? ConfirmTokenHash { get; set; }

    /// <summary>The fingerprint of the token in the link to withdraw, made at the confirmation.</summary>
    public string? WithdrawTokenHash { get; set; }

    /// <summary>When the receipt left; <c>null</c> when it has not (the mail server failed), so that the link of the confirmation,
    /// used again, sends it again.</summary>
    public DateTimeOffset? ReceiptSentAt { get; set; }

    /// <summary>When a mail last left for this signature (the confirmation link, or the answer to a second request), so that a signer who tries again does not send a flood of mails.</summary>
    public DateTimeOffset? ConfirmationSentAt { get; set; }

    /// <summary>The reference the signer holds.</summary>
    public string Reference => PetitionRules.Reference(PetitionId, Id);
}
