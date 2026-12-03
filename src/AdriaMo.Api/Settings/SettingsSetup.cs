namespace AdriaMo.Api.Settings;

/// <summary>Registers the typed settings, checked when the application starts.</summary>
internal static class SettingsSetup
{
    /// <summary>Binds and validates every section.</summary>
    /// <param name="services">The services.</param>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The services, for chaining.</returns>
    public static IServiceCollection AddAdriaMoSettings(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<StorageOptions>().Bind(configuration.GetSection(StorageOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<BuildingOptions>()
            .Bind(configuration.GetSection(BuildingOptions.Section))
            .ValidateDataAnnotations()
            .Validate(o => TimeZoneInfo.TryFindSystemTimeZoneById(o.TimeZone, out _), "Building:TimeZone is not a known time zone.")
            .ValidateOnStart();
        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.Section))
            .ValidateDataAnnotations()
            .Validate(
                o => string.IsNullOrWhiteSpace(o.BootstrapUserName) == string.IsNullOrWhiteSpace(o.BootstrapPasswordFile),
                "Auth:BootstrapUserName and Auth:BootstrapPasswordFile go together.")
            .ValidateOnStart();
        services.AddOptions<PublishOptions>().Bind(configuration.GetSection(PublishOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<MailOptions>()
            .Bind(configuration.GetSection(MailOptions.Section))
            .ValidateDataAnnotations()
            .Validate(o => string.IsNullOrWhiteSpace(o.Host) || !string.IsNullOrWhiteSpace(o.From), "Mail:Host needs Mail:From.")
            .Validate(
                o => o.Security != MailOptions.NoSecurity || string.IsNullOrWhiteSpace(o.UserName),
                "Mail:Security=None is for a mail catcher with no login: a password would travel unprotected.")
            .Validate(
                o => string.IsNullOrWhiteSpace(o.UserName) == string.IsNullOrWhiteSpace(o.PasswordFile),
                "Mail:UserName and Mail:PasswordFile go together.")
            .Validate(
                o => o.PublicBaseUrl is not { } text
                    || (Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" && !text.EndsWith('/')),
                "Mail:PublicUrl is an http(s) address without a trailing slash.")
            .Validate(
                o => o.AdminBaseUrl is not { } text
                    || (Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" && !text.EndsWith('/')),
                "Mail:AdminUrl is an http(s) address without a trailing slash.")
            .ValidateOnStart();
        services.AddOptions<PetitionOptions>()
            .Bind(configuration.GetSection(PetitionOptions.Section))
            .ValidateDataAnnotations()
            .Validate(
                o => o.PublicOriginOrNull is not { } text
                    || (Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" && url.AbsolutePath == "/" && !text.EndsWith('/')),
                "Petitions:PublicOrigin is an http(s) address with no path, like https://example.org.")
            .ValidateOnStart();
        services.AddOptions<VisioOptions>()
            .Bind(configuration.GetSection(VisioOptions.Section))
            .Validate(
                o => o.Stun().All(u => u.StartsWith("stun:", StringComparison.Ordinal) || u.StartsWith("stuns:", StringComparison.Ordinal)),
                "Visio:StunUrls are stun: or stuns: addresses.")
            .Validate(
                o => o.Turn().All(u => u.StartsWith("turn:", StringComparison.Ordinal) || u.StartsWith("turns:", StringComparison.Ordinal)),
                "Visio:TurnUrls are turn: or turns: addresses.")
            .Validate(
                o => (o.Turn().Count == 0) == string.IsNullOrWhiteSpace(o.TurnUserName)
                    && string.IsNullOrWhiteSpace(o.TurnUserName) == string.IsNullOrWhiteSpace(o.TurnPasswordFile),
                "Visio:TurnUrls, Visio:TurnUserName and Visio:TurnPasswordFile go together.")
            .ValidateOnStart();
        services.AddOptions<NetworkOptions>().Bind(configuration.GetSection(NetworkOptions.Section));
        return services;
    }
}
