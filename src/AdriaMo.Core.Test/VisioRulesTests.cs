using AdriaMo.Core.Visio;

namespace AdriaMo.Core.Test;

public sealed class VisioRulesTests
{
    [Theory]
    [InlineData("offer")]
    [InlineData("answer")]
    [InlineData("candidate")]
    public void A_signalling_message_of_a_known_kind_with_something_in_it_is_accepted(string type)
    {
        VisioRules.CheckSignal(type, "{\"sdp\":\"v=0\"}").Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hangup")]
    [InlineData("OFFER")]
    public void A_signalling_message_of_an_unknown_kind_is_refused(string? type)
    {
        VisioRules.CheckSignal(type, "x")["type"].Should().Equal("Unknown");
    }

    [Fact]
    public void A_signalling_message_must_carry_something_of_reasonable_length()
    {
        VisioRules.CheckSignal("offer", null)["data"].Should().Equal("Required");
        VisioRules.CheckSignal("offer", "")["data"].Should().Equal("Required");
        VisioRules.CheckSignal("offer", new string('a', VisioRules.MaxSignalLength)).Should().BeEmpty();
        VisioRules.CheckSignal("offer", new string('a', VisioRules.MaxSignalLength + 1))["data"].Should().Equal("TooLong");
    }

    [Fact]
    public void A_credential_for_the_relay_is_the_hmac_of_its_expiry_and_account_under_the_shared_secret()
    {
        // The value a coturn with `use-auth-secret` computes for this secret and this login, worked out apart (HMAC-SHA1, base 64).
        var now = DateTimeOffset.FromUnixTimeSeconds(1796425200) - VisioRules.RelayCredentialLifetime;

        var (userName, credential) = VisioRules.RelayCredential("secret-du-relais", "eric", now);

        userName.Should().Be("1796425200:eric");
        credential.Should().Be("Y9YfCNI6pNbi8CDTVS3TZZ9uxtY=");
    }

    [Fact]
    public void A_credential_for_the_relay_expires_after_hours_and_differs_by_account_and_secret()
    {
        var now = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

        var eric = VisioRules.RelayCredential("un secret", "eric", now);

        VisioRules.RelayCredentialLifetime.Should().Be(TimeSpan.FromHours(8));
        eric.UserName.Should().StartWith($"{(now + TimeSpan.FromHours(8)).ToUnixTimeSeconds()}:");
        VisioRules.RelayCredential("un secret", "marie", now).Credential.Should().NotBe(eric.Credential);
        VisioRules.RelayCredential("un autre secret", "eric", now).Credential.Should().NotBe(eric.Credential);
        VisioRules.RelayCredential("un secret", "eric", now.AddHours(1)).UserName.Should().NotBe(eric.UserName);
    }

    [Fact]
    public void A_browser_is_in_the_room_until_it_has_been_silent_longer_than_the_limit()
    {
        var seen = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

        VisioRules.IsPresent(seen, seen.AddSeconds(5)).Should().BeTrue();
        VisioRules.IsPresent(seen, seen + VisioRules.SilenceLimit).Should().BeTrue("exactly the limit is still in");
        VisioRules.IsPresent(seen, seen + VisioRules.SilenceLimit + TimeSpan.FromSeconds(1)).Should().BeFalse();
    }
}
