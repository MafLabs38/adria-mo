using AdriaMo.Api.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Test;

/// <summary>The settings of the video room (spec §16): what is refused, and what blank means.</summary>
public sealed class VisioSettingsTests
{
    [Theory]
    [InlineData("http://exemple.test:3478")]
    [InlineData("stun:a.exemple.test:3478, turn:b.exemple.test")]
    public void A_stun_address_of_the_wrong_kind_is_refused(string value)
    {
        var read = () => VisioSettings(new() { ["Visio:StunUrls"] = value });

        read.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void A_relay_address_of_the_wrong_kind_is_refused()
    {
        var read = () => VisioSettings(new() { ["Visio:TurnUrls"] = "stun:exemple.test", ["Visio:TurnSecretFile"] = "/run/secrets/turn" });

        read.Should().Throw<OptionsValidationException>();
    }

    [Theory]
    [InlineData("Visio:TurnUrls", "turn:relais.exemple.test:3478", "Visio:TurnSecretFile", "")]
    [InlineData("Visio:TurnSecretFile", "/run/secrets/turn", "Visio:TurnUrls", "")]
    public void A_relay_needs_its_addresses_and_its_secret_together(string key, string value, string otherKey, string otherValue)
    {
        var read = () => VisioSettings(new() { [key] = value, [otherKey] = otherValue });

        read.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void Nothing_set_or_blank_variables_mean_no_server()
    {
        VisioSettings([]).Stun().Should().BeEmpty();
        var blank = VisioSettings(new() { ["Visio:StunUrls"] = " ", ["Visio:TurnUrls"] = "", ["Visio:TurnSecretFile"] = "" });
        blank.Stun().Should().BeEmpty();
        blank.Turn().Should().BeEmpty();
    }

    [Fact]
    public void Addresses_are_split_on_commas_and_spaces_and_a_relay_is_accepted_with_its_secret()
    {
        var settings = VisioSettings(new()
        {
            ["Visio:StunUrls"] = "stun:a.exemple.test:3478, stuns:b.exemple.test:5349",
            ["Visio:TurnUrls"] = "turn:relais.exemple.test:3478 turns:relais.exemple.test:5349",
            ["Visio:TurnSecretFile"] = "/run/secrets/turn",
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
