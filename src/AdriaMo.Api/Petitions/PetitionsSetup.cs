using System.Threading.RateLimiting;
using AdriaMo.Api.Settings;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Petitions;

/// <summary>What the public calls of the petitions need around them: a limit per address, and the one other site allowed.</summary>
internal static class PetitionsSetup
{
    /// <summary>Registers the rate limit and the CORS policy of the public calls.</summary>
    /// <param name="services">The services.</param>
    /// <returns>The services, for chaining.</returns>
    public static IServiceCollection AddPetitionsAccess(this IServiceCollection services)
    {
        services.AddRateLimiter(limiter =>
        {
            AddPerAddress(limiter, PetitionEndpoints.SignLimiter, 1);
            // A signature is three calls (a puzzle, its answer, the signature): the puzzle gets room for retries.
            AddPerAddress(limiter, PetitionEndpoints.PuzzleLimiter, 3);
        });

        // No CORS anywhere else (spec §2.1). The public calls allow the one site the settings name, no cookie, and the header
        // of the application, which keeps a plain form of another site from reaching them.
        services.AddOptions<CorsOptions>().Configure<IOptions<PetitionOptions>>((cors, petitions) =>
            cors.AddPolicy(PetitionEndpoints.CorsPolicy, policy =>
            {
                if (petitions.Value.PublicOriginOrNull is { } origin)
                {
                    policy.WithOrigins(origin).WithMethods("GET", "POST").WithHeaders("Content-Type", Security.AppHeaderMiddleware.Header);
                }
            }));
        services.AddCors();
        return services;
    }

    private static void AddPerAddress(RateLimiterOptions limiter, string name, int factor) =>
        limiter.AddPolicy(name, context =>
        {
            var perMinute = context.RequestServices.GetRequiredService<IOptions<PetitionOptions>>().Value.SignaturesPerMinute * factor;
            return RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
        });
}
