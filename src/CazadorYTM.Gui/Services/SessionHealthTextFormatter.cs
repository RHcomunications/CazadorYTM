namespace CazadorYTM.Gui.Services;

using System;
using CazadorYTM.Core.Services;

/// <summary>
/// Formatea mensajes localizados y accesibles para NVDA a partir de <see cref="SessionHealthResult"/>.
/// Nunca expone valores de cookies.
/// </summary>
public static class SessionHealthTextFormatter
{
    public static bool HasBrowserFallback(string? browser)
    {
        return !string.IsNullOrWhiteSpace(browser) &&
               !browser.Equals("Ninguno", StringComparison.OrdinalIgnoreCase) &&
               !browser.Equals("None", StringComparison.OrdinalIgnoreCase);
    }

    public static string Format(SessionHealthResult result, string? cookiesBrowser = null)
    {
        var loc = LocalizationService.Instance;

        return result.Status switch
        {
            SessionHealthStatus.Connected when !string.IsNullOrWhiteSpace(result.AccountName) =>
                string.Format(loc["SessionStatusConnectedWithAccount"], result.AccountName),
            SessionHealthStatus.Connected =>
                loc["SessionStatusConnectedGeneric"],
            SessionHealthStatus.ConnectedOffline =>
                loc["SessionStatusConnectedOffline"],
            SessionHealthStatus.Expired =>
                loc["SessionStatusExpired"],
            SessionHealthStatus.MissingLoginInfo =>
                loc["SessionStatusMissingLoginInfo"],
            SessionHealthStatus.NoFile when result.IsFileUnreadable =>
                loc["SessionStatusFileUnreadable"],
            SessionHealthStatus.NoFile when HasBrowserFallback(cookiesBrowser) =>
                string.Format(loc["SessionStatusNoFileBrowserFallback"], cookiesBrowser!.Trim()),
            _ =>
                loc["CookiesNoFileConfigured"]
        };
    }
}
