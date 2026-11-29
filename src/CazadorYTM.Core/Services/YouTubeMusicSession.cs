namespace CazadorYTM.Core.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Sesión autenticada para YouTube Music basada en cookies Netscape vigentes.
/// Validación de expiración y LOGIN_INFO inspirada en KeyTune de Eduardo Ferreira (github.com/Ed-Fe/KeyTune, MIT).
/// </summary>
public sealed class YouTubeMusicSession
{
    private const string DefaultOrigin = "https://music.youtube.com";

    private static readonly string[] PrimarySessionCookieNames =
    {
        "SID", "__Secure-3PSID", "__Secure-1PSID"
    };

    public string CookieHeader { get; }
    public string Sapisid { get; }
    public int AccountIndex { get; }

    private YouTubeMusicSession(string cookieHeader, string sapisid, int accountIndex)
    {
        CookieHeader = cookieHeader;
        Sapisid = sapisid;
        AccountIndex = accountIndex;
    }

    public static YouTubeMusicSession? TryCreate(string? cookiesPath, int accountIndex = 0, DateTimeOffset? now = null)
    {
        if (!CookieService.TryParseNetscapeFile(cookiesPath, out var entries, out _, out _, out _))
        {
            return null;
        }

        var nowUnix = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        return TryCreateFromEntries(entries, accountIndex, nowUnix, out _);
    }

    internal static YouTubeMusicSession? TryCreateFromEntries(
        IReadOnlyList<CookieEntry> entries,
        int accountIndex,
        long nowUnixSeconds,
        out SessionHealthResult localFailure)
    {
        var ytEntries = entries.Where(e => CookieService.IsYouTubeSessionDomain(e.Domain)).ToList();
        var resolved = ResolveBestByName(ytEntries, nowUnixSeconds);

        var expiredAuthNames = new List<string>();
        bool HasValid(string name, out CookieEntry? entry)
        {
            if (resolved.TryGetValue(name, out var found))
            {
                entry = found;
                if (CookieService.IsCookieExpired(found, nowUnixSeconds))
                {
                    if (!expiredAuthNames.Contains(name, StringComparer.Ordinal))
                    {
                        expiredAuthNames.Add(name);
                    }
                    return false;
                }
                return true;
            }
            entry = null;
            return false;
        }

        var hasLoginInfo = HasValid("LOGIN_INFO", out var loginInfoEntry);
        var hasSapisid = HasValid("SAPISID", out var sapisidEntry);
        CookieEntry? authCookieEntry = hasSapisid ? sapisidEntry : null;

        if (authCookieEntry == null && HasValid("__Secure-3PAPISID", out var secure3pEntry))
        {
            authCookieEntry = secure3pEntry;
            hasSapisid = true;
        }

        var presentPrimarySession = PrimarySessionCookieNames.Where(resolved.ContainsKey).ToList();
        var hasAnyValidPrimarySession = presentPrimarySession.Count == 0;
        foreach (var primaryName in presentPrimarySession)
        {
            if (HasValid(primaryName, out _))
            {
                hasAnyValidPrimarySession = true;
            }
        }

        if (!hasLoginInfo && loginInfoEntry == null)
        {
            localFailure = new SessionHealthResult(SessionHealthStatus.MissingLoginInfo);
            return null;
        }

        if (!hasSapisid && authCookieEntry == null && expiredAuthNames.Count == 0)
        {
            localFailure = new SessionHealthResult(SessionHealthStatus.MissingLoginInfo);
            return null;
        }

        if (!hasLoginInfo || !hasSapisid || !hasAnyValidPrimarySession)
        {
            localFailure = new SessionHealthResult(
                SessionHealthStatus.Expired,
                ExpiredAuthCookies: expiredAuthNames.Count > 0 ? expiredAuthNames : null,
                IsLocalExpiration: true);
            return null;
        }

        var validCookies = resolved.Values
            .Where(c => !CookieService.IsCookieExpired(c, nowUnixSeconds))
            .Select(c => $"{c.Name}={c.Value}");

        var cookieHeader = string.Join("; ", validCookies);
        localFailure = new SessionHealthResult(SessionHealthStatus.ConnectedOffline);
        return new YouTubeMusicSession(cookieHeader, authCookieEntry!.Value, Math.Max(0, accountIndex));
    }

    private static Dictionary<string, CookieEntry> ResolveBestByName(
        IEnumerable<CookieEntry> entries,
        long nowUnixSeconds)
    {
        var best = new Dictionary<string, CookieEntry>(StringComparer.Ordinal);
        foreach (var candidate in entries)
        {
            if (!best.TryGetValue(candidate.Name, out var current) ||
                GetPriorityScore(candidate, nowUnixSeconds) >= GetPriorityScore(current, nowUnixSeconds))
            {
                best[candidate.Name] = candidate;
            }
        }
        return best;
    }

    private static int GetPriorityScore(CookieEntry entry, long nowUnixSeconds)
    {
        var score = 0;
        if (!CookieService.IsCookieExpired(entry, nowUnixSeconds))
        {
            score += 100;
        }
        if (entry.Path == "/")
        {
            score += 20;
        }

        var domain = entry.Domain.Trim().ToLowerInvariant();
        score += domain switch
        {
            "music.youtube.com" => 10,
            ".music.youtube.com" => 8,
            "youtube.com" => 6,
            ".youtube.com" => 4,
            _ => 0
        };
        return score;
    }

    public string CreateAuthorizationHeader(DateTimeOffset now, string origin = DefaultOrigin)
    {
        var timestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var payload = $"{timestamp} {Sapisid} {origin}";
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        return $"SAPISIDHASH {timestamp}_{hash}";
    }

    public override string ToString() => $"YouTubeMusicSession {{ AccountIndex = {AccountIndex} }}";
}
