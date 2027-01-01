using System;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace All_in_One_Messenger.Services.RemoteAi;

/// <summary>
/// The link and the token of the Web App, as entered in the settings.
/// </summary>
public static class RemoteAiSettings
{
    public const string UrlKey = "RemoteAiUrl";
    public const string TokenKey = "RemoteAiToken";

    /// <summary>
    /// Only accepts the link of a deployed Web App, so the token is never sent anywhere else.
    /// </summary>
    public static bool TryParseUrl(string? text, [NotNullWhen(true)] out Uri? url)
    {
        bool valid = Uri.TryCreate(text?.Trim(), UriKind.Absolute, out url)
            && url.Scheme == Uri.UriSchemeHttps
            && url.Host == "script.google.com"
            && url.AbsolutePath.EndsWith("/exec", StringComparison.Ordinal);

        if (!valid) url = null;
        return valid;
    }

    /// <summary>
    /// Encrypt with DPAPI: only this Windows user on this computer can read it back.
    /// </summary>
    public static string Protect(string token) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));

    /// <summary>
    /// Returns null when there is nothing stored or it cannot be read, e.g. copied from another computer.
    /// </summary>
    public static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;

        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return null;
        }
    }
}
