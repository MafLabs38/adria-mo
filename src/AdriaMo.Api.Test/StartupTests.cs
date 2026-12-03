using System.Net;
using System.Net.Http.Json;

namespace AdriaMo.Api.Test;

[Trait("Category", "Integration")]
public sealed class StartupTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Login_attempts_from_one_address_are_limited()
    {
        await using var factory = new SettingsFactory(new() { ["Auth:LoginAttemptsPerMinute"] = "2" });
        var client = factory.Client();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await client.PostAsJsonAsync("/api/v1/auth/login", new { userName = "x", password = "y" }, Ct)).StatusCode);
        }

        statuses.Should().Equal(HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Pairing_attempts_are_limited_like_the_login()
    {
        await using var factory = new SettingsFactory(new() { ["Auth:LoginAttemptsPerMinute"] = "2" });
        var client = factory.Client();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await client.PostAsJsonAsync("/api/v1/auth/pair", new { code = "pas-un-code" }, Ct)).StatusCode);
        }

        statuses.Should().Equal(HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Behind_the_proxy_each_client_address_has_its_own_login_limit()
    {
        await using var factory = new SettingsFactory(new() { ["Auth:LoginAttemptsPerMinute"] = "2", ["Network:BehindProxy"] = "true" });
        var client = factory.Client();
        async Task<HttpStatusCode> LoginFromAsync(string address)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login") { Content = JsonContent.Create(new { userName = "x", password = "y" }) };
            request.Headers.Add("X-Forwarded-For", address);
            return (await client.SendAsync(request, Ct)).StatusCode;
        }

        for (var i = 0; i < 2; i++)
        {
            await LoginFromAsync("203.0.113.1");
        }

        (await LoginFromAsync("203.0.113.1")).Should().Be(HttpStatusCode.TooManyRequests);
        (await LoginFromAsync("203.0.113.2")).Should().Be(HttpStatusCode.Unauthorized, "another client is not held back by the first");
    }

    [Fact]
    public async Task A_super_admin_password_breaking_the_rules_stops_the_start()
    {
        await using var factory = new SettingsFactory([], bootstrapPassword: "court");

        var start = factory.Client;
        start.Should().Throw<InvalidOperationException>().WithMessage("*TooShort*");
    }

    [Fact]
    public async Task An_unknown_time_zone_stops_the_start()
    {
        await using var factory = new SettingsFactory(new() { ["Building:TimeZone"] = "Mars/Olympus" });

        var start = factory.Client;
        start.Should().Throw<Microsoft.Extensions.Options.OptionsValidationException>();
    }

    [Fact]
    public async Task Without_bootstrap_settings_the_back_end_starts_without_account()
    {
        await using var factory = new SettingsFactory(new() { ["Auth:BootstrapUserName"] = "", ["Auth:BootstrapPasswordFile"] = "" });
        var response = await factory.Client().PostAsJsonAsync("/api/v1/auth/login", new { userName = AdriaMoFactory.SuperAdmin, password = AdriaMoFactory.SuperAdminPassword }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_user_name_without_its_password_file_stops_the_start()
    {
        await using var factory = new SettingsFactory(new() { ["Auth:BootstrapPasswordFile"] = "" });

        var start = factory.Client;
        start.Should().Throw<Microsoft.Extensions.Options.OptionsValidationException>();
    }

    [Theory]
    [InlineData("Mail:Host", "smtp.exemple.test", "Mail:From", "")]
    [InlineData("Mail:From", "asso@exemple.test", "Mail:Host", "")]
    [InlineData("Mail:UserName", "asso", "Mail:PasswordFile", "")]
    [InlineData("Mail:PublicUrl", "https://exemple.test/constats/", "Mail:Host", "")]
    [InlineData("Mail:PublicUrl", "ftp://exemple.test", "Mail:Host", "")]
    [InlineData("Mail:Security", "Tls", "Mail:Host", "")]
    [InlineData("Mail:MaxPhotoMegabytes", "100", "Mail:Host", "")]
    public async Task Mail_settings_that_do_not_hold_together_stop_the_start(string key, string value, string otherKey, string otherValue)
    {
        await using var factory = new SettingsFactory(new() { [key] = value, [otherKey] = otherValue });

        var start = factory.Client;
        start.Should().Throw<Microsoft.Extensions.Options.OptionsValidationException>();
    }

    [Fact]
    public async Task Blank_mail_settings_are_no_mail_not_an_error()
    {
        // What a compose file gives for a variable that is not set: an empty text.
        await using var factory = new SettingsFactory(new() { ["Mail:Host"] = "", ["Mail:From"] = "", ["Mail:PublicUrl"] = "", ["Mail:UserName"] = "" });
        var admin = await factory.AdminAsync("sansmail");

        var info = await admin.GetFromJsonAsync<Mails.MailInfo>("/api/v1/mail/info", Ct);

        info!.Configured.Should().BeFalse();
        info.HasPublicLink.Should().BeFalse();
    }

    private sealed class SettingsFactory(Dictionary<string, string?> settings, string bootstrapPassword = AdriaMoFactory.SuperAdminPassword)
        : AdriaMoFactory
    {
        protected override IDictionary<string, string?> Settings => settings;

        protected override string BootstrapPassword => bootstrapPassword;
    }
}
