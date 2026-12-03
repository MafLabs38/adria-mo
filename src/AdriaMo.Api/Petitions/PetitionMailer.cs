using System.Globalization;
using AdriaMo.Api.Data;
using AdriaMo.Api.Mails;
using AdriaMo.Api.Settings;
using AdriaMo.Core.Mails;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Petitions;

/// <summary>
/// The mails a signer gets (spec §14): the link to confirm, the receipt with the reference, and the answer to someone who has
/// already signed. Short sentences and one thing to do: the readers are not at ease with a screen.
/// </summary>
/// <param name="transport">Takes the mail out of the back end.</param>
/// <param name="mail">The mail settings.</param>
/// <param name="building">The building settings.</param>
/// <param name="petitions">The petition settings.</param>
/// <param name="time">The clock.</param>
internal sealed class PetitionMailer(
    IMailTransport transport,
    IOptions<MailOptions> mail,
    IOptions<BuildingOptions> building,
    IOptions<PetitionOptions> petitions,
    TimeProvider time)
{
    private readonly Queue<DateTimeOffset> _sent = new();
    private readonly object _gate = new();

    /// <summary>Whether a mail can leave: a server and a public address for the links are set.</summary>
    public bool IsAvailable => mail.Value.IsConfigured && mail.Value.PublicBaseUrl is not null;

    /// <summary>
    /// Takes one mail out of the hour's budget (<see cref="PetitionOptions.MailsPerHour"/>), whoever it is for: the sender's address
    /// is also the one of the mails to the landlord, and its reputation must not depend on strangers. A mail is counted when it is
    /// planned, sent or not, so that a flood of failures does not escape the cap. The budget lives in memory: a restart gives it back.
    /// </summary>
    /// <returns><c>false</c> when this hour's mails are all used.</returns>
    public bool TryReserve()
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            while (_sent.Count > 0 && _sent.Peek() <= now - TimeSpan.FromHours(1))
            {
                _sent.Dequeue();
            }

            if (_sent.Count >= petitions.Value.MailsPerHour)
            {
                return false;
            }

            _sent.Enqueue(now);
            return true;
        }
    }

    /// <summary>Sends the link that confirms a signature.</summary>
    /// <param name="petition">The petition.</param>
    /// <param name="signature">The signature, with its address.</param>
    /// <param name="token">The secret of the link.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>When the mail has been handed to the server.</returns>
    public Task SendConfirmationAsync(Petition petition, PetitionSignature signature, string token, CancellationToken cancellationToken) =>
        transport.SendAsync(ConfirmationMail(petition, signature, token), cancellationToken);

    /// <summary>Sends the receipt of a confirmed signature, with the link to withdraw it.</summary>
    /// <param name="petition">The petition.</param>
    /// <param name="signature">The signature, confirmed.</param>
    /// <param name="withdrawToken">The secret of the link to withdraw.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>When the mail has been handed to the server.</returns>
    public Task SendReceiptAsync(Petition petition, PetitionSignature signature, string withdrawToken, CancellationToken cancellationToken) =>
        transport.SendAsync(ReceiptMail(petition, signature, withdrawToken), cancellationToken);

    /// <summary>Tells someone who signs again that they already have.</summary>
    /// <param name="petition">The petition.</param>
    /// <param name="signature">The signature, confirmed.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>When the mail has been handed to the server.</returns>
    public Task SendAlreadySignedAsync(Petition petition, PetitionSignature signature, CancellationToken cancellationToken) =>
        transport.SendAsync(AlreadySignedMail(petition, signature), cancellationToken);

    /// <summary>The mail that carries the link to confirm.</summary>
    /// <param name="petition">The petition.</param>
    /// <param name="signature">The signature.</param>
    /// <param name="token">The secret of the link.</param>
    /// <returns>The mail.</returns>
    public OutgoingMail ConfirmationMail(Petition petition, PetitionSignature signature, string token)
    {
        var body = $"""
            Bonjour {signature.FirstName},

            Vous avez demandé à signer la pétition :
            « {petition.Title} »

            Pour que votre signature compte, ouvrez ce lien, puis appuyez sur le bouton « Je confirme » :
            {Link(petition, "confirmer", token)}

            Si ce n’est pas vous, ne faites rien. Personne ne signera à votre place.
            Ce lien ne sert que quelques jours.
            """;
        return Compose(signature, $"Confirmez votre signature : {MailText.SingleLine(petition.Title)}", body);
    }

    /// <summary>The receipt of a confirmed signature.</summary>
    /// <param name="petition">The petition.</param>
    /// <param name="signature">The signature, confirmed.</param>
    /// <param name="withdrawToken">The secret of the link to withdraw.</param>
    /// <returns>The mail.</returns>
    public OutgoingMail ReceiptMail(Petition petition, PetitionSignature signature, string withdrawToken)
    {
        var body = $"""
            Bonjour {signature.FirstName},

            Votre signature est enregistrée. Merci.

            Pétition : « {petition.Title} »
            Signataire : {signature.FirstName} {signature.LastName}
            Enregistrée le {LocalTime(signature.ConfirmedAt)}
            Votre référence : {signature.Reference}

            Gardez ce mail : c’est votre preuve. Le code de contrôle du texte que vous avez signé est :
            {petition.Fingerprint}
            Il change si un seul mot du texte change.

            Si vous voulez retirer votre signature, ouvrez ce lien, puis appuyez sur le bouton :
            {Link(petition, "retirer", withdrawToken)}
            Votre nom et votre adresse seront alors effacés.
            """;
        return Compose(signature, $"Votre signature est enregistrée : {MailText.SingleLine(petition.Title)}", body);
    }

    /// <summary>The answer to someone who signs a second time.</summary>
    /// <param name="petition">The petition.</param>
    /// <param name="signature">The signature, confirmed.</param>
    /// <returns>The mail.</returns>
    public OutgoingMail AlreadySignedMail(Petition petition, PetitionSignature signature)
    {
        var body = $"""
            Bonjour {signature.FirstName},

            Vous avez déjà signé la pétition « {petition.Title} ».
            Votre signature est enregistrée depuis le {LocalTime(signature.ConfirmedAt)}.
            Votre référence : {signature.Reference}

            Il n’y a rien d’autre à faire. Merci !
            """;
        return Compose(signature, $"Vous avez déjà signé : {MailText.SingleLine(petition.Title)}", body);
    }

    private OutgoingMail Compose(PetitionSignature signature, string subject, string body) => new(
        mail.Value.From!,
        mail.Value.FromName,
        [signature.Email!],
        [],
        [],
        subject,
        body.ReplaceLineEndings("\n"),
        []);

    private string Link(Petition petition, string action, string token) =>
        $"{mail.Value.PublicBaseUrl}/petition/?n={petition.Id}#{action}={token}";

    private string LocalTime(DateTimeOffset? instant)
    {
        if (instant is not { } at)
        {
            return "";
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(building.Value.TimeZone);
        var local = TimeZoneInfo.ConvertTime(at, zone);
        return string.Create(CultureInfo.InvariantCulture, $"{MailText.LongDate(DateOnly.FromDateTime(local.DateTime))} à {local:HH:mm}");
    }
}
