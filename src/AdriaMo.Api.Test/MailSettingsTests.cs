using AdriaMo.Api.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Test;

/// <summary>The mail settings (spec §9): what holds together, and what an unset compose variable means.</summary>
public sealed class MailSettingsTests
{
    [Theory]
    [InlineData("Mail:Host", "smtp.exemple.test", "Mail:From", "")]
    [InlineData("Mail:UserName", "asso", "Mail:PasswordFile", "")]
    [InlineData("Mail:PublicUrl", "https://exemple.test/constats/", "Mail:Host", "")]
    [InlineData("Mail:PublicUrl", "ftp://exemple.test", "Mail:Host", "")]
    [InlineData("Mail:Security", "Tls", "Mail:Host", "")]
    [InlineData("Mail:MaxPhotoMegabytes", "100", "Mail:Host", "")]
    public void Mail_settings_that_do_not_hold_together_are_refused(string key, string value, string otherKey, string otherValue)
    {
        // The settings are checked when the host starts; here they are read directly, which raises the same error without a host.
        var read = () => MailSettings(new() { [key] = value, [otherKey] = otherValue });

        read.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void A_login_is_refused_without_encryption_because_the_password_would_travel_unprotected()
    {
        var read = () => MailSettings(new()
        {
            ["Mail:Host"] = "smtp.exemple.test",
            ["Mail:From"] = "asso@exemple.test",
            ["Mail:Security"] = "None",
            ["Mail:UserName"] = "asso",
            ["Mail:PasswordFile"] = "/run/secrets/smtp",
        });

        read.Should().Throw<OptionsValidationException>().WithMessage("*mail catcher with no login*");
    }

    [Fact]
    public void A_catcher_with_no_login_needs_no_encryption()
    {
        var settings = MailSettings(new() { ["Mail:Host"] = "mail", ["Mail:From"] = "asso@exemple.test", ["Mail:Security"] = "None" });

        settings.IsConfigured.Should().BeTrue();
    }

    [Fact]
    public void A_sender_without_a_host_is_no_mail_not_an_error()
    {
        // A compose file may set the sender while the host is not set.
        var settings = MailSettings(new() { ["Mail:From"] = "asso@exemple.test" });

        settings.IsConfigured.Should().BeFalse();
    }

    [Fact]
    public void Blank_mail_settings_are_no_mail_not_an_error()
    {
        // What a compose file gives for a variable that is not set: an empty text.
        var settings = MailSettings(new() { ["Mail:Host"] = "", ["Mail:From"] = "", ["Mail:PublicUrl"] = "", ["Mail:UserName"] = "" });

        settings.IsConfigured.Should().BeFalse();
        settings.PublicBaseUrl.Should().BeNull();
    }

    [Fact]
    public void A_complete_mail_setting_is_accepted_and_its_address_trimmed()
    {
        var settings = MailSettings(new() { ["Mail:Host"] = "smtp.exemple.test", ["Mail:From"] = "asso@exemple.test", ["Mail:PublicUrl"] = " https://exemple.test/constats " });

        settings.IsConfigured.Should().BeTrue();
        settings.PublicBaseUrl.Should().Be("https://exemple.test/constats");
    }

    private static MailOptions MailSettings(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        using var provider = new ServiceCollection()
            .AddAdriaMoSettings(configuration)
            .BuildServiceProvider();
        return provider.GetRequiredService<IOptions<MailOptions>>().Value;
    }
}
