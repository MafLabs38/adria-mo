using AdriaMo.Api.Settings;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace AdriaMo.Api.Mails;

/// <summary>A file joined to a mail.</summary>
/// <param name="FileName">The name the recipient sees.</param>
/// <param name="Path">The file on disk.</param>
internal sealed record MailAttachment(string FileName, string Path);

/// <summary>A mail ready to leave (spec §9): plain text and attachments.</summary>
/// <param name="From">The sender address.</param>
/// <param name="FromName">The name shown next to it, or <c>null</c>.</param>
/// <param name="To">The To addresses.</param>
/// <param name="Cc">The Cc addresses.</param>
/// <param name="Bcc">The Bcc addresses.</param>
/// <param name="Subject">The subject, on one line.</param>
/// <param name="Body">The text.</param>
/// <param name="Attachments">The files joined.</param>
internal sealed record OutgoingMail(
    string From,
    string? FromName,
    IReadOnlyList<string> To,
    IReadOnlyList<string> Cc,
    IReadOnlyList<string> Bcc,
    string Subject,
    string Body,
    IReadOnlyList<MailAttachment> Attachments);

/// <summary>Takes a mail out of the back end: the SMTP server in production, a fake in the tests.</summary>
internal interface IMailTransport
{
    /// <summary>Sends a mail.</summary>
    /// <param name="mail">The mail.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>When the mail has been handed to the server.</returns>
    Task SendAsync(OutgoingMail mail, CancellationToken cancellationToken);
}

/// <summary>Sends through the SMTP server of the settings, in the administrator's name (spec §9).</summary>
/// <param name="options">The mail settings.</param>
internal sealed class SmtpMailTransport(IOptions<MailOptions> options) : IMailTransport
{
    /// <inheritdoc />
    public async Task SendAsync(OutgoingMail mail, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mail);
        var smtp = options.Value;
        if (!smtp.IsConfigured)
        {
            throw new InvalidOperationException("Mail is not configured.");
        }

        using var message = await BuildAsync(mail, cancellationToken);
        using var client = new SmtpClient();
        await client.ConnectAsync(smtp.Host!, smtp.Port, ChooseSecurity(smtp), cancellationToken);
        if (!string.IsNullOrWhiteSpace(smtp.UserName))
        {
            await client.AuthenticateAsync(smtp.UserName, await ReadPasswordAsync(smtp.PasswordFile!, cancellationToken), cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);
        // The server has the mail: a cancelled request must not make the send look as if it had failed.
        await client.DisconnectAsync(true, CancellationToken.None);
    }

    internal static async Task<MimeMessage> BuildAsync(OutgoingMail mail, CancellationToken cancellationToken)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(mail.FromName ?? "", mail.From));
        message.To.AddRange(mail.To.Select(address => MailboxAddress.Parse(address)));
        message.Cc.AddRange(mail.Cc.Select(address => MailboxAddress.Parse(address)));
        message.Bcc.AddRange(mail.Bcc.Select(address => MailboxAddress.Parse(address)));
        message.Subject = mail.Subject;
        var body = new BodyBuilder { TextBody = mail.Body };
        foreach (var attachment in mail.Attachments)
        {
            body.Attachments.Add(attachment.FileName, await File.ReadAllBytesAsync(attachment.Path, cancellationToken));
        }

        message.Body = body.ToMessageBody();
        return message;
    }

    internal static SecureSocketOptions ChooseSecurity(MailOptions smtp)
    {
        if (smtp.Security == MailOptions.NoSecurity)
        {
            return SecureSocketOptions.None;
        }

        return smtp.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
    }

    // Read at each send, so a rotated secret is picked up; Google shows app passwords in groups separated by spaces.
    internal static async Task<string> ReadPasswordAsync(string file, CancellationToken cancellationToken)
    {
        var raw = await File.ReadAllTextAsync(file, cancellationToken);
        return string.Concat(raw.Where(c => !char.IsWhiteSpace(c)));
    }
}
