using AdriaMo.Api.Mails;
using AdriaMo.Api.Settings;
using MailKit.Security;
using MimeKit;

namespace AdriaMo.Api.Test;

/// <summary>What the SMTP transport builds and chooses, without a server: the parts of it that are pure.</summary>
public sealed class SmtpMailTransportTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_message_carries_the_sender_every_recipient_the_subject_the_text_and_the_named_attachments()
    {
        var folder = Directory.CreateTempSubdirectory("adria-mo-mail-").FullName;
        try
        {
            var photo = Path.Join(folder, "0123abcd.jpg");
            await File.WriteAllBytesAsync(photo, [1, 2, 3, 4], Ct);
            var mail = new OutgoingMail(
                "asso@exemple.test",
                "Adria MO",
                ["gestion@exemple.test"],
                ["suivi@exemple.test"],
                ["archive@exemple.test"],
                "Parties communes",
                "Bonjour",
                [new MailAttachment("constat-12-3.jpg", photo)]);

            using var message = await SmtpMailTransport.BuildAsync(mail, Ct);

            message.From.Mailboxes.Should().ContainSingle().Which.Should().Match<MailboxAddress>(a => a.Address == "asso@exemple.test" && a.Name == "Adria MO");
            message.To.Mailboxes.Select(a => a.Address).Should().Equal("gestion@exemple.test");
            message.Cc.Mailboxes.Select(a => a.Address).Should().Equal("suivi@exemple.test");
            message.Bcc.Mailboxes.Select(a => a.Address).Should().Equal("archive@exemple.test");
            message.Subject.Should().Be("Parties communes");
            message.TextBody.Should().Be("Bonjour");
            var attachment = message.Attachments.Should().ContainSingle().Subject.Should().BeOfType<MimePart>().Subject;
            attachment.FileName.Should().Be("constat-12-3.jpg");
            attachment.ContentType.MimeType.Should().Be("image/jpeg");
            using var content = new MemoryStream();
            await attachment.Content!.DecodeToAsync(content, Ct);
            content.ToArray().Should().Equal(1, 2, 3, 4);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("StartTls", 587, SecureSocketOptions.StartTls)]
    [InlineData("StartTls", 465, SecureSocketOptions.SslOnConnect)]
    [InlineData("None", 1025, SecureSocketOptions.None)]
    [InlineData("None", 465, SecureSocketOptions.None)]
    public void The_encryption_follows_the_setting_and_the_port(string security, int port, SecureSocketOptions expected) =>
        SmtpMailTransport.ChooseSecurity(new MailOptions { Security = security, Port = port }).Should().Be(expected);

    [Fact]
    public async Task The_password_is_read_from_the_file_without_the_spaces_google_shows_in_app_passwords()
    {
        var file = Path.Join(Path.GetTempPath(), "adria-mo-smtp-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(file, "abcd efgh ijkl mnop\n", Ct);
        try
        {
            (await SmtpMailTransport.ReadPasswordAsync(file, Ct)).Should().Be("abcdefghijklmnop");
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_transport_that_is_not_configured_refuses_to_send()
    {
        var transport = new SmtpMailTransport(Microsoft.Extensions.Options.Options.Create(new MailOptions()));
        var mail = new OutgoingMail("a@exemple.test", null, ["b@exemple.test"], [], [], "x", "y", []);

        var send = () => transport.SendAsync(mail, Ct);

        await send.Should().ThrowAsync<InvalidOperationException>();
    }
}
