namespace CazadorYTM.Core;

using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

public static class Helpers
{
    private static readonly Regex BidiAndSurrogateRegex = new(@"[\ud800-\udfff\u202e\u202a-\u202d\u200e\u200f\u2066-\u2069]", RegexOptions.Compiled);
    private static readonly Regex InvalidFileCharsRegex = new(@"[\\/*?:""<>|]", RegexOptions.Compiled);
    private static readonly Regex ControlCharsRegex = new(@"[\x00-\x1f\x7f]", RegexOptions.Compiled);
    private static readonly Regex LogUrlCredentialsRegex = new(@"((?:https?|socks4a?|socks5h?)://[^/\s:@]+:)([^/\s@]+)(@)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LogSensitiveParamsRegex = new(@"((?:token|key|sig|lsig|ip|pass|password|signature|cookie|cookies|auth|api_key|po_token|pot|access_token)=)([^&\s#\)'\""]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LogAuthHeaderRegex = new(@"(?i)\b(Cookie|Set-Cookie)[""']?\s*[:=]\s*[^\r\n]+", RegexOptions.Compiled);
    private static readonly Regex LogSensitiveCookiesRegex = new(@"(?i)\b(SAPISID|__Secure-3PAPISID|__Secure-1PAPISID|__Secure-3PSID|__Secure-1PSID|__Secure-3PSIDTS|__Secure-1PSIDTS|__Secure-3PSIDCC|__Secure-1PSIDCC|SIDCC|OSID|__Secure-OSID|LSID|__Host-1PLSID|__Host-3PLSID|VISITOR_INFO1_LIVE|SID|HSID|SSID|LOGIN_INFO|APISID|Authorization)[""']?\s*[:=]\s*[""']?(?:(?:Bearer|Basic|Token|SAPISID(?:1P|3P)?HASH)\s+)?[^\s;,""'}\]]+", RegexOptions.Compiled);
    private static readonly Regex LogWhitespaceTokenRegex = new(@"(?i)\b(SAPISID|__Secure-3PAPISID|__Secure-1PAPISID|__Secure-3PSID|__Secure-1PSID|__Secure-3PSIDTS|__Secure-1PSIDTS|__Secure-3PSIDCC|__Secure-1PSIDCC|SIDCC|OSID|__Secure-OSID|LSID|__Host-1PLSID|__Host-3PLSID|VISITOR_INFO1_LIVE|SID|HSID|SSID|LOGIN_INFO|APISID)\s+[^\s;,""'}\]]+", RegexOptions.Compiled);
    private static readonly Regex LogBearerTokenRegex = new(@"(?i)\bBearer\s+[^\s;,""'}\]]+", RegexOptions.Compiled);
    private static readonly Regex LogSapisidHashRegex = new(@"(?i)\bSAPISID(?:1P|3P)?HASH\s+[^\s;,""'}\]]+", RegexOptions.Compiled);
    private static readonly Regex LogGenericUserProfileRegex = new(@"(?i)[A-Za-z]:[/\\]{1,2}Users[/\\]{1,2}[^/\\\s""'<>|]+", RegexOptions.Compiled);
    private static readonly Regex LogNetscapeLineRegex = new(@"(?:#HttpOnly_)?[^\s#]+\t(?:TRUE|FALSE)\t[^\t]+\t(?:TRUE|FALSE)\t-?\d+(?:\.\d+)?\t[^\t]+\t[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string GetBaseDir()
    {
        var entry = Assembly.GetEntryAssembly();
        if (entry?.GetName().Name == "CazadorYTM.Gui")
            return AppContext.BaseDirectory;
        return AppDomain.CurrentDomain.BaseDirectory;
    }

    public static string SanitizeFilename(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "pista_audio";

        name = BidiAndSurrogateRegex.Replace(name, "");
        name = InvalidFileCharsRegex.Replace(name, "_");
        name = ControlCharsRegex.Replace(name, "");

        string ext = Path.GetExtension(name);
        string stem = Path.GetFileNameWithoutExtension(name);

        if (ReservedDeviceNames.Contains(stem.Trim()))
            stem += "_";

        stem = stem.Trim().TrimEnd('.');
        if (string.IsNullOrEmpty(stem))
            stem = "pista_audio";

        string result = stem + ext;
        if (result.Length > 120)
        {
            int maxStemLen = Math.Max(1, 120 - ext.Length);
            result = stem.Length > maxStemLen ? stem.Substring(0, maxStemLen) + ext : stem + ext;
        }
        return result.TrimEnd('.');
    }

    public static string SanitizeFolderName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Lista_Descargas";

        name = BidiAndSurrogateRegex.Replace(name, "");
        name = InvalidFileCharsRegex.Replace(name, "_");
        name = ControlCharsRegex.Replace(name, "");

        if (ReservedDeviceNames.Contains(name.Trim()))
            name += "_";

        name = name.Trim().TrimEnd('.');
        if (string.IsNullOrEmpty(name))
            name = "Lista_Descargas";

        if (name.Length > 150)
            name = name.Substring(0, 150).TrimEnd('.');

        return name;
    }

    public static bool IsUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return Uri.TryCreate(text, UriKind.Absolute, out var parsed) &&
               (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps) &&
               !string.IsNullOrEmpty(parsed.Host);
    }

    public static string FormatDuration(double? seconds)
    {
        if (seconds is null) return string.Empty;
        try
        {
            int total = (int)Math.Floor(seconds.Value);
            if (total <= 0) return "00:00";
            int hours = total / 3600;
            int mins = (total % 3600) / 60;
            int secs = total % 60;
            return hours > 0 ? $"{hours}:{mins:D2}:{secs:D2}" : $"{mins:D2}:{secs:D2}";
        }
        catch
        {
            return string.Empty;
        }
    }

    public static (int ok, int warn, int err) SummarizeResults(List<Models.ResultadoArchivo> results)
    {
        int ok = 0, warn = 0, err = 0;
        foreach (var r in results)
        {
            if (r.Ok)
            {
                if (r.Advertencias.Count > 0) warn++;
                else ok++;
            }
            else err++;
        }
        return (ok, warn, err);
    }

    public static string GetAppDataDir()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string path = Path.Combine(appData, "CazadorYTM");
        try { Directory.CreateDirectory(path); }
        catch
        {
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".CazadorYTM");
            try { Directory.CreateDirectory(path); }
            catch
            {
                path = Path.GetTempPath();
                Directory.CreateDirectory(path);
            }
        }
        return path;
    }

    public static string GetDefaultCookiesPath() => Path.Combine(GetAppDataDir(), "cookies.txt");

    public static string SanitizeLogMessage(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return string.Empty;
        if (msg.Length > 16384) msg = msg[..16384] + "…";
        msg = LogNetscapeLineRegex.Replace(msg, "<netscape-cookie-line-redacted>");
        msg = LogUrlCredentialsRegex.Replace(msg, "$1********$3");
        msg = LogAuthHeaderRegex.Replace(msg, "$1: ********");
        msg = LogSensitiveCookiesRegex.Replace(msg, "$1=********");
        msg = LogWhitespaceTokenRegex.Replace(msg, "$1 ********");
        msg = LogBearerTokenRegex.Replace(msg, "Bearer ********");
        msg = LogSapisidHashRegex.Replace(msg, "SAPISIDHASH ********");
        msg = LogSensitiveParamsRegex.Replace(msg, "$1********");

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            msg = msg.Replace(userProfile, "<USERPROFILE>", StringComparison.OrdinalIgnoreCase);
            var forwardSlashProfile = userProfile.Replace('\\', '/');
            msg = msg.Replace(forwardSlashProfile, "<USERPROFILE>", StringComparison.OrdinalIgnoreCase);
            var jsonEscapedProfile = userProfile.Replace("\\", "\\\\");
            msg = msg.Replace(jsonEscapedProfile, "<USERPROFILE>", StringComparison.OrdinalIgnoreCase);
        }
        msg = LogGenericUserProfileRegex.Replace(msg, "<USERPROFILE>");

        return msg;
    }

    private static readonly Regex TemplatePlaceholderRegex = new(@"\{(\d+)\}", RegexOptions.Compiled);

    public static string FormatTemplate(string template, params string[] values)
    {
        if (string.IsNullOrEmpty(template) || values == null || values.Length == 0)
        {
            return template ?? string.Empty;
        }

        return TemplatePlaceholderRegex.Replace(template, match =>
        {
            if (int.TryParse(match.Groups[1].Value, out var index) && index >= 0 && index < values.Length)
            {
                return values[index] ?? string.Empty;
            }
            return match.Value;
        });
    }
}

public static class JsonHelper
{
    private static readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public static string Serialize<T>(T obj) => JsonSerializer.Serialize(obj, _options);
    public static T? Deserialize<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, _options); }
        catch { return null; }
    }

    public static bool TryDeserialize<T>(string json, out T? result, out Exception? error) where T : class
    {
        try
        {
            result = JsonSerializer.Deserialize<T>(json, _options);
            error = null;
            return result != null;
        }
        catch (Exception ex)
        {
            result = null;
            error = ex;
            return false;
        }
    }
}