using AdriaMo.Api.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Test;

/// <summary>The petition settings (spec §14): the one other site allowed to sign, and the limits.</summary>
public sealed class PetitionSettingsTests
{
    [Theory]
    [InlineData("https://exemple.test/constats")]
    [InlineData("https://exemple.test/")]
    [InlineData("ftp://exemple.test")]
    [InlineData("exemple.test")]
    public void A_public_origin_with_a_path_or_a_wrong_scheme_is_refused(string origin) =>
        FluentActions.Invoking(() => Settings(new() { ["Petitions:PublicOrigin"] = origin })).Should().Throw<OptionsValidationException>();

    [Theory]
    [InlineData("Petitions:SignaturesPerMinute", "0")]
    [InlineData("Petitions:SignaturesPerMinute", "5000")]
    [InlineData("Petitions:MailsPerHour", "0")]
    [InlineData("Petitions:MailsPerHour", "20000")]
    [InlineData("Petitions:PendingDays", "0")]
    [InlineData("Petitions:PendingDays", "400")]
    public void A_limit_out_of_range_is_refused(string key, string value) =>
        FluentActions.Invoking(() => Settings(new() { [key] = value })).Should().Throw<OptionsValidationException>();

    [Fact]
    public void An_unset_origin_means_the_site_is_served_from_the_same_address()
    {
        var settings = Settings(new() { ["Petitions:PublicOrigin"] = "  " });

        settings.PublicOriginOrNull.Should().BeNull();
        settings.SignaturesPerMinute.Should().Be(10);
        settings.MailsPerHour.Should().Be(200);
        settings.PendingDays.Should().Be(7);
    }

    [Fact]
    public void A_clean_origin_is_accepted_and_trimmed() =>
        Settings(new() { ["Petitions:PublicOrigin"] = " https://residents.exemple.test " }).PublicOriginOrNull.Should().Be("https://residents.exemple.test");

    private static PetitionOptions Settings(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        using var provider = new ServiceCollection().AddAdriaMoSettings(configuration).BuildServiceProvider();
        return provider.GetRequiredService<IOptions<PetitionOptions>>().Value;
    }
}
