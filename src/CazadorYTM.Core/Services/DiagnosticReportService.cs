namespace CazadorYTM.Core.Services;

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Genera un reporte de diagnóstico seguro y sanitizado para soporte técnico,
/// ocultando credenciales de proxy, cookies/tokens de sesión y rutas de perfil de usuario.
/// </summary>
public static partial class DiagnosticReportService
{
    [GeneratedRegex(@"(https?|socks4a?|socks5h?)://[^/\s:@]+:[^/\s@]+@", RegexOptions.IgnoreCase)]
    private static partial Regex ProxyCredentialsRegex();

    [GeneratedRegex(@"(?i)\b(SAPISID|__Secure-3PAPISID|__Secure-1PAPISID|__Secure-3PSID|__Secure-1PSID|__Secure-3PSIDTS|__Secure-1PSIDTS|__Secure-3PSIDCC|__Secure-1PSIDCC|SIDCC|OSID|__Secure-OSID|LSID|__Host-1PLSID|__Host-3PLSID|VISITOR_INFO1_LIVE|SID|HSID|SSID|LOGIN_INFO|APISID|Authorization)[""']?\s*[:=]\s*[""']?(?:(?:Bearer|Basic|Token|SAPISID(?:1P|3P)?HASH)\s+)?[^\s;,""'}\]]+", RegexOptions.None)]
    private static partial Regex SensitiveTokenRegex();

    [GeneratedRegex(@"(?i)\b(Cookie|Set-Cookie)[""']?\s*[:=]\s*[^\r\n]+", RegexOptions.None)]
    private static partial Regex CookieHeaderRegex();

    [GeneratedRegex(@"(?i)\bBearer\s+[^\s;,""'}\]]+", RegexOptions.None)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"(?i)\bSAPISID(?:1P|3P)?HASH\s+[^\s;,""'}\]]+", RegexOptions.None)]
    private static partial Regex SapisidHashRegex();

    [GeneratedRegex(@"(?:#HttpOnly_)?[^\s#]+\t(?:TRUE|FALSE)\t[^\t]+\t(?:TRUE|FALSE)\t-?\d+(?:\.\d+)?\t[^\t]+\t[^\r\n]+", RegexOptions.IgnoreCase)]
    private static partial Regex NetscapeCookieLineRegex();

    [GeneratedRegex(@"(?i)\b(SAPISID|__Secure-3PAPISID|__Secure-1PAPISID|__Secure-3PSID|__Secure-1PSID|__Secure-3PSIDTS|__Secure-1PSIDTS|__Secure-3PSIDCC|__Secure-1PSIDCC|SIDCC|OSID|__Secure-OSID|LSID|__Host-1PLSID|__Host-3PLSID|VISITOR_INFO1_LIVE|SID|HSID|SSID|LOGIN_INFO|APISID)\s+[^\s;,""'}\]]+", RegexOptions.None)]
    private static partial Regex WhitespaceTokenRegex();

    [GeneratedRegex(@"(?i)([?&])(cookie|cookies|sig|lsig|ip|pass|password|signature|key|po_token|pot|token|auth|api_key|access_token)=[^&\s""']+", RegexOptions.None)]
    private static partial Regex SensitiveQueryParamRegex();

    [GeneratedRegex(@"(?i)[A-Za-z]:[/\\]{1,2}Users[/\\]{1,2}[^/\\\s""'<>|]+", RegexOptions.None)]
    private static partial Regex GenericUserProfileRegex();

    public static string BuildReport(
        AppConfig config,
        string baseDir,
        string? recentLogs = null,
        int maxLogLines = 200)
    {
        ArgumentNullException.ThrowIfNull(config);
        baseDir = string.IsNullOrWhiteSpace(baseDir) ? Helpers.GetBaseDir() : baseDir;

        var sb = new StringBuilder(4096);
        sb.AppendLine("============================================================");
        sb.AppendLine($"  {Constants.AppTitle} — Diagnostic Report");
        sb.AppendLine("============================================================");
        sb.AppendLine($"Generated (UTC):   {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z");
        sb.AppendLine($"App Version:       {Constants.AppVersion}");
        sb.AppendLine($"OS:                {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET Runtime:      {RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})");
        sb.AppendLine($"UI Language:       {config.Get("language", "es")}");
        sb.AppendLine();

        sb.AppendLine("[Engines]");
        sb.AppendLine($"  yt-dlp:          {(BinaryUpdater.IsYtdlpInstalled(baseDir) ? BinaryUpdater.GetLocalYtdlpVersion(baseDir) ?? "Installed" : "Not installed")}");
        sb.AppendLine($"  FFmpeg:          {(BinaryUpdater.IsFfmpegInstalled(baseDir) ? BinaryUpdater.GetLocalFfmpegVersion(baseDir) ?? "Installed" : "Not installed")}");
        sb.AppendLine($"  Deno:            {(BinaryUpdater.IsDenoInstalled(baseDir) ? BinaryUpdater.GetLocalDenoVersion(baseDir) ?? "Installed" : "Not installed")}");
        sb.AppendLine();

        sb.AppendLine("[Configuration (Sanitized)]");
        sb.AppendLine($"  Format:          {config.Get("format", "mp3")}");
        sb.AppendLine($"  Bitrate:         {config.Get("bitrate", "320K")}");
        sb.AppendLine($"  Concurrency:     {config.Get("max_concurrent", 3)}");
        sb.AppendLine($"  SponsorBlock:    {config.Get("sponsorblock", true)}");
        sb.AppendLine($"  Normalize:       {config.Get("normalize", true)}");
        sb.AppendLine($"  Embed Lyrics:    {config.Get("embed_lyrics", false)}");
        sb.AppendLine($"  Trim Silence:    {config.Get("trim_silence", false)}");
        sb.AppendLine($"  LRCLIB Fallback: {config.Get("lyrics_api_fallback", true)}");
        sb.AppendLine($"  Startup Tab:     {config.Get("startup_tab", "Descarga")}");
        sb.AppendLine($"  Proxy Configured:{(!string.IsNullOrWhiteSpace(config.Get("proxy", string.Empty)) ? " Yes (redacted)" : " No")}");

        var cookiesBrowser = config.Get("cookies_browser", "Ninguno");
        var cookiesPath = config.Get("cookies_path", Helpers.GetDefaultCookiesPath());
        var cookiesFileExists = !string.IsNullOrWhiteSpace(cookiesPath) && File.Exists(cookiesPath);
        var cookiesBytes = cookiesFileExists ? new FileInfo(cookiesPath).Length : 0L;
        sb.AppendLine($"  Cookies Browser: {cookiesBrowser}");
        sb.AppendLine($"  Cookies File:    {(cookiesFileExists ? $"Present ({cookiesBytes} bytes, content redacted)" : "Absent")}");
        sb.AppendLine();

        sb.AppendLine($"[Recent Logs (up to last {Math.Max(1, maxLogLines)} lines, sanitized)]");
        if (string.IsNullOrWhiteSpace(recentLogs))
        {
            sb.AppendLine("  (no logs available)");
        }
        else
        {
            var lines = recentLogs
                .Replace("\r\n", "\n")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var tail = lines.Skip(Math.Max(0, lines.Length - Math.Max(1, maxLogLines)));
            foreach (var line in tail)
            {
                sb.AppendLine(SanitizeText(line));
            }
        }

        return sb.ToString();
    }

    public const string DownloadDiagnosticFilename = "_DIAGNOSTICO_DESCARGA.txt";

    public static string GetDefaultFallbackLogDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.GetTempPath();
        }
        return Path.Combine(localAppData, "CazadorYTM");
    }

    public static string BuildDownloadDiagnosticReport(
        string? commandLine,
        int exitCode,
        bool timedOut,
        bool canceled,
        TimeSpan duration,
        string? capturedStdout,
        string? capturedStderr,
        string? extractedFilePath,
        System.Collections.Generic.IEnumerable<string>? candidatePaths,
        System.Collections.Generic.IEnumerable<string>? diskChecks,
        string? baseDir = null,
        string? summaryLine = null)
    {
        baseDir = string.IsNullOrWhiteSpace(baseDir) ? Helpers.GetBaseDir() : baseDir;
        var sb = new StringBuilder(4096);
        sb.AppendLine("============================================================");
        sb.AppendLine($"  {Constants.AppTitle} — Download Diagnostic Report");
        sb.AppendLine("============================================================");
        sb.AppendLine($"Generated (UTC):   {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z");
        sb.AppendLine($"App Version:       {Constants.AppVersion}");
        sb.AppendLine($"yt-dlp Version:    {(BinaryUpdater.IsYtdlpInstalled(baseDir) ? BinaryUpdater.GetLocalYtdlpVersion(baseDir) ?? "Installed" : "Not installed")}");
        sb.AppendLine($"FFmpeg Version:    {(BinaryUpdater.IsFfmpegInstalled(baseDir) ? BinaryUpdater.GetLocalFfmpegVersion(baseDir) ?? "Installed" : "Not installed")}");
        if (!string.IsNullOrWhiteSpace(summaryLine))
        {
            sb.AppendLine($"Summary:           {SanitizeDiagnosticLine(summaryLine)}");
        }
        sb.AppendLine($"Exit Code:         {exitCode}");
        sb.AppendLine($"Timed Out:         {timedOut}");
        sb.AppendLine($"Canceled:          {canceled}");
        sb.AppendLine($"Duration (ms):     {(long)duration.TotalMilliseconds}");
        sb.AppendLine($"Command:           {SanitizeDiagnosticLine(commandLine ?? "(unavailable)")}");
        sb.AppendLine($"Captured Path:     {SanitizeDiagnosticLine(string.IsNullOrWhiteSpace(extractedFilePath) ? "(none)" : extractedFilePath)}");
        sb.AppendLine();

        sb.AppendLine("[Candidate Paths]");
        if (candidatePaths != null)
        {
            var any = false;
            foreach (var p in candidatePaths)
            {
                any = true;
                sb.AppendLine($"  - {SanitizeDiagnosticLine(p)}");
            }
            if (!any) sb.AppendLine("  (none)");
        }
        else
        {
            sb.AppendLine("  (none)");
        }
        sb.AppendLine();

        sb.AppendLine("[Disk Checks]");
        if (diskChecks != null)
        {
            var any = false;
            foreach (var check in diskChecks)
            {
                any = true;
                sb.AppendLine($"  - {SanitizeDiagnosticLine(check)}");
            }
            if (!any) sb.AppendLine("  (none)");
        }
        else
        {
            sb.AppendLine("  (none)");
        }
        sb.AppendLine();

        sb.AppendLine("[Captured Standard Output (sanitized)]");
        sb.AppendLine(string.IsNullOrWhiteSpace(capturedStdout) ? "  (empty)" : SanitizeDiagnosticLine(capturedStdout));
        sb.AppendLine();

        sb.AppendLine("[Captured Standard Error (sanitized)]");
        sb.AppendLine(string.IsNullOrWhiteSpace(capturedStderr) ? "  (empty)" : SanitizeDiagnosticLine(capturedStderr));

        return sb.ToString();
    }

    public static string? WriteDownloadDiagnosticFile(
        string? targetFolder,
        string content,
        string? fallbackDir = null)
    {
        var safeContent = SanitizeDiagnosticLine(content ?? string.Empty);
        if (!string.IsNullOrWhiteSpace(targetFolder))
        {
            try
            {
                Directory.CreateDirectory(targetFolder);
                var primaryPath = Path.Combine(targetFolder, DownloadDiagnosticFilename);
                File.WriteAllText(primaryPath, safeContent, Encoding.UTF8);
                return primaryPath;
            }
            catch
            {
                // Fall back to user-local directory below.
            }
        }

        try
        {
            var fb = string.IsNullOrWhiteSpace(fallbackDir) ? GetDefaultFallbackLogDirectory() : fallbackDir;
            Directory.CreateDirectory(fb);
            var fallbackPath = Path.Combine(fb, DownloadDiagnosticFilename);
            File.WriteAllText(fallbackPath, safeContent, Encoding.UTF8);
            return fallbackPath;
        }
        catch
        {
            return null;
        }
    }

    private static string SanitizeDiagnosticLine(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return Helpers.SanitizeLogMessage(SanitizeText(text));
    }

    public static string SanitizeText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = NetscapeCookieLineRegex().Replace(text, "<netscape-cookie-line-redacted>");
        result = ProxyCredentialsRegex().Replace(result, "$1://<redacted>@");
        result = CookieHeaderRegex().Replace(result, "$1: <redacted>");
        result = SensitiveTokenRegex().Replace(result, "$1=<redacted>");
        result = WhitespaceTokenRegex().Replace(result, "$1 <redacted>");
        result = BearerTokenRegex().Replace(result, "Bearer <redacted>");
        result = SapisidHashRegex().Replace(result, "SAPISIDHASH <redacted>");
        result = SensitiveQueryParamRegex().Replace(result, "$1$2=<redacted>");

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            result = result.Replace(userProfile, "<USERPROFILE>", StringComparison.OrdinalIgnoreCase);
            result = result.Replace(userProfile.Replace('\\', '/'), "<USERPROFILE>", StringComparison.OrdinalIgnoreCase);
            result = result.Replace(userProfile.Replace("\\", "\\\\"), "<USERPROFILE>", StringComparison.OrdinalIgnoreCase);
        }
        result = GenericUserProfileRegex().Replace(result, "<USERPROFILE>");

        return result;
    }
}
