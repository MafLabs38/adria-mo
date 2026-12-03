using System.Security.Cryptography;
using System.Text;

namespace AdriaMo.Core.Petitions;

/// <summary>
/// The secret in the link of a mail (spec §14): a long random text the signer holds, of which the back end keeps only the
/// fingerprint, so that a copy of the database confirms or withdraws nothing.
/// </summary>
public static class PetitionToken
{
    /// <summary>The number of random bytes behind a token (192 bits).</summary>
    public const int Bytes = 24;

    /// <summary>Makes a new token.</summary>
    /// <returns>The token, in URL-safe characters.</returns>
    public static string Create() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(Bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The fingerprint the back end keeps of a token.</summary>
    /// <param name="token">The token.</param>
    /// <returns>SHA-256, as lower-case hexadecimal.</returns>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
