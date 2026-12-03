using AdriaMo.Api.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Test;

/// <summary>The settings of the video room (spec §16): what is refused, and what blank means.</summary>
public sealed class VisioSettingsTests
{
    [Theory]
    [InlineData("Visio:StunUrls", "http://exemple.test:3478")]
    [InlineData("Visio:StunUrls", "stun:a.exemple.test:3478, turn:b.exemple.test")]
    [InlineData("Visio:TurnUrls", "stun:exemple.test")]
    public void Addresses_of_the_wrong_kind_are_refused(string key, string value)
    {
        var read = () => VisioSettings(new() { [key] = value, ["Visio:TurnUserName"] = "x", ["Visio:TurnPasswordFile"] = "/run/secrets/turn" });

        read.Should().Throw<OptionsValidationException>();
    }

    [Theory]
    [InlineData("Visio:TurnUrls", "turn:relais.exemple.test:3478", "Visio:TurnUserName", "")]
    [InlineData("Visio:TurnUserName", "essai", "Visio:TurnUrls", "")]
    public void A_relay_needs_its_addresses_and_its_login_together(string key, string value, string otherKey, string otherValue)
    {
        var read = () => VisioSettings(new() { [key] = value, [otherKey] = otherValue, ["Visio:TurnPasswordFile"] = "/run/secrets/turn" });

        read.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void A_login_on_the_relay_needs_a_password_file()
    {
        var read = () => VisioSettings(new() { ["Visio:TurnUrls"] = "turn:relais.exemple.test", ["Visio:TurnUserName"] = "essai" });

        read.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void Nothing_set_or_blank_variables_mean_no_server()
    {
        VisioSettings([]).Stun().Should().BeEmpty();
        var blank = VisioSettings(new() { ["Visio:StunUrls"] = " ", ["Visio:TurnUrls"] = "", ["Visio:TurnUserName"] = "" });
        blank.Stun().Should().BeEmpty();
        blank.Turn().Should().BeEmpty();
    }

    [Fact]
    public void Addresses_are_split_on_commas_and_spaces_and_a_relay_is_accepted_with_its_login()
    {
        var settings = VisioSettings(new()
        {
            ["Visio:StunUrls"] = "stun:a.exemple.test:3478, stuns:b.exemple.test:5349",
            ["Visio:TurnUrls"] = "turn:relais.exemple.test:3478 turns:relais.exemple.test:5349",
            ["Visio:TurnUserName"] = "essai",
            ["Visio:TurnPasswordFile"] = "/run/secrets/turn",
        });

        settings.Stun().Should().Equal("stun:a.exemple.test:3478", "stuns:b.exemple.test:5349");
        settings.Turn().Should().Equal("turn:relais.exemple.test:3478", "turns:relais.exemple.test:5349");
    }

    private static VisioOptions VisioSettings(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        using var provider = new ServiceCollection()
            .AddAdriaMoSettings(configuration)
            .BuildServiceProvider();
        return provider.GetRequiredService<IOptions<VisioOptions>>().Value;
    }
}
