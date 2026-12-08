using System.Security.Cryptography;
using System.Text;

namespace Jellyfin.Plugin.ArtworkKeeper.Api;

/// <summary>
/// Checks the webhook key. It may come as <c>?key=</c>, or as the password of HTTP Basic auth (Radarr
/// and Sonarr's webhook Username/Password fields; any username), which keeps it out of URLs and proxy logs.
/// </summary>
public static class WebhookKey
{
    /// <summary>Whether a request carries the key.</summary>
    /// <param name="expected">The plugin's key.</param>
    /// <param name="queryKey">The <c>key</c> query parameter, if any.</param>
    /// <param name="authorization">The <c>Authorization</c> header, if any.</param>
    /// <returns>True when either carries the key.</returns>
    public static bool Matches(string? expected, string? queryKey, string? authorization)
    {
        if (string.IsNullOrEmpty(expected))
        {
            return false;
        }

        return Same(queryKey, expected) || Same(BasicPassword(authorization), expected);
    }

    private static string? BasicPassword(string? authorization)
    {
        if (authorization is null || !authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(authorization["Basic ".Length..].Trim()));
            var colon = decoded.IndexOf(':', StringComparison.Ordinal);
            return colon < 0 ? null : decoded[(colon + 1)..];
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static bool Same(string? given, string expected) =>
        given is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));
}
