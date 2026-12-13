namespace CazadorYTM.Core.Services;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using CazadorYTM.Core;

public class CookieEntry
{
    public string Domain { get; set; } = string.Empty;
    public bool IncludeSubdomains { get; set; } = true;
    public string Path { get; set; } = "/";
    public bool Secure { get; set; } = true;
    public long Expiration { get; set; } = 0;
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public class CookiesStatusInfo
{
    public bool Exists { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string FormattedSize => FileSizeBytes > 1024 ? $"{FileSizeBytes / 1024.0:F1} KB" : $"{FileSizeBytes} bytes";
    public DateTime? LastModified { get; set; }
    public int EstimatedCookieCount { get; set; }
    public bool HasYouTubeAuthCookies { get; set; }
    public List<string> DetectedAuthKeys { get; set; } = new();
}

public static class CookieService
{
    private const long MaxCookieFileBytes = 20 * 1024 * 1024;

    private static readonly string[] AuthCookieKeys = new[]
    {
        "SID", "HSID", "SSID", "LOGIN_INFO", "SAPISID", "APISID", "__Secure-3PSID", "__Secure-1PSID", "__Secure-3PAPISID"
    };

    private static readonly HashSet<string> AllowedBrowsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "firefox", "edge", "opera", "brave", "vivaldi", "chromium"
    };

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>Valida que el navegador pertenezca a la lista blanca estricta para --cookies-from-browser.</summary>
    public static bool IsAllowedBrowser(string? browser)
    {
        if (string.IsNullOrEmpty(browser))
        {
            return false;
        }

        // Sin espacios, rutas, perfiles (:), keyrings (+) ni flags (-)
        return AllowedBrowsers.Contains(browser);
    }

    /// <summary>Permite solo dominios de YouTube/Google necesarios para sesiones y yt-dlp.</summary>
    public static bool IsAllowedCookieDomain(string? domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            return false;
        }

        var host = domain.Trim().TrimStart('.').ToLowerInvariant();
        if (host.Length == 0)
        {
            return false;
        }

        return host is "youtube.com" or "google.com" or "googlevideo.com"
            || host.EndsWith(".youtube.com", StringComparison.Ordinal)
            || host.EndsWith(".google.com", StringComparison.Ordinal)
            || host.EndsWith(".googlevideo.com", StringComparison.Ordinal);
    }

    /// <summary>Filtra un texto Netscape reteniendo únicamente cookies de dominios YouTube/Google válidos.</summary>
    public static string FilterAllowedDomainsNetscape(string netscapeText)
    {
        if (string.IsNullOrWhiteSpace(netscapeText))
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.AppendLine("# Netscape HTTP Cookie File");
        sb.AppendLine("# https://curl.se/docs/http-cookies.html");
        sb.AppendLine();

        foreach (var rawLine in netscapeText.Split('\n'))
        {
            var line = rawLine.TrimStart('\uFEFF').TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            var hasHttpOnly = trimmed.StartsWith("#HttpOnly_", StringComparison.Ordinal);
            if (!hasHttpOnly && trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            var parseLine = hasHttpOnly ? trimmed.Substring("#HttpOnly_".Length) : trimmed;
            var parts = parseLine.Split('\t');
            if (parts.Length < 7)
            {
                continue;
            }

            var domain = parts[0].Trim();
            var name = parts[5].Trim();
            var value = parts[6].Trim();
            if (name.Length == 0 ||
                string.IsNullOrWhiteSpace(value) ||
                value.Equals("deleted", StringComparison.OrdinalIgnoreCase) ||
                !IsAllowedCookieDomain(domain))
            {
                continue;
            }

            sb.AppendLine(trimmed);
        }

        return sb.ToString();
    }

    private static void DeleteResidualJsonIfExists(string targetPath)
    {
        try
        {
            var jsonPath = Path.ChangeExtension(targetPath, ".json");
            if (!string.IsNullOrEmpty(jsonPath) &&
                !jsonPath.Equals(targetPath, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(jsonPath))
            {
                File.Delete(jsonPath);
            }
        }
        catch { }
    }

    /// <summary>Cuenta entradas Netscape válidas sin tocar el disco.</summary>
    private static int CountNetscapeEntries(string netscapeText)
    {
        var count = 0;
        foreach (var rawLine in netscapeText.Split('\n'))
        {
            var line = rawLine.TrimStart('\uFEFF').Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#") && !line.StartsWith("#HttpOnly_")) continue;
            var parts = line.Split('\t');
            if (parts.Length >= 7 &&
                !string.IsNullOrWhiteSpace(parts[0]) &&
                !string.IsNullOrWhiteSpace(parts[5]) &&
                !string.IsNullOrWhiteSpace(parts[6]) &&
                !parts[6].Trim().Equals("deleted", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }
        return count;
    }

    internal static long ParseExpirationSeconds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return 0;
        }

        if (double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
            !double.IsNaN(parsed) && !double.IsInfinity(parsed) && parsed >= 0)
        {
            return parsed >= long.MaxValue ? long.MaxValue : (long)parsed;
        }

        return -1;
    }

    internal static string EnsureNetscapeHeader(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return string.Empty;
        }

        var normalized = content.TrimStart('\uFEFF').Trim();
        var firstNewLine = normalized.IndexOfAny(new[] { '\r', '\n' });
        var firstLine = (firstNewLine >= 0 ? normalized[..firstNewLine] : normalized).Trim();

        if (firstLine.StartsWith("# Netscape HTTP Cookie File", StringComparison.OrdinalIgnoreCase) ||
            firstLine.StartsWith("# HTTP Cookie File", StringComparison.OrdinalIgnoreCase))
        {
            return normalized;
        }

        return "# Netscape HTTP Cookie File\n# https://curl.se/docs/http-cookies.html\n\n" + normalized;
    }

    /// <summary>
    /// Escribe en un temporal único y reemplaza el destino de forma atómica,
    /// para no destruir un archivo válido si la escritura falla a medias.
    /// </summary>
    private static void WriteAllTextAtomic(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content, Utf8NoBom);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }

    public static bool RepairBomIfNeeded(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var header = new byte[3];
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (input.Read(header, 0, header.Length) < header.Length ||
                    header[0] != 0xEF || header[1] != 0xBB || header[2] != 0xBF)
                {
                    return false;
                }

                using var output = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None);
                input.CopyTo(output);
            }

            File.Move(tempPath, path, overwrite: true);
            return true;
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }

        return false;
    }

    internal static bool IsYouTubeSessionDomain(string? domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            return false;
        }

        var normalized = domain.Trim().ToLowerInvariant();
        return normalized is "youtube.com" or ".youtube.com" or "music.youtube.com" or ".music.youtube.com";
    }

    internal static bool IsCookieExpired(CookieEntry entry, long nowUnixSeconds)
    {
        return entry.Expiration < 0 || (entry.Expiration > 0 && entry.Expiration <= nowUnixSeconds);
    }

    /// <summary>
    /// Parsea un archivo de cookies en formato Netscape de forma segura (sin exponer valores en excepciones).
    /// </summary>
    internal static bool TryParseNetscapeFile(
        string? path,
        out List<CookieEntry> entries,
        out string contentSha256,
        out bool fileTooLarge,
        out bool readError)
    {
        entries = new List<CookieEntry>();
        contentSha256 = string.Empty;
        fileTooLarge = false;
        readError = false;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        byte[] bytes;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length > MaxCookieFileBytes)
            {
                fileTooLarge = true;
                return false;
            }

            bytes = new byte[stream.Length];
            var offset = 0;
            while (offset < bytes.Length)
            {
                var read = stream.Read(bytes, offset, bytes.Length - offset);
                if (read == 0)
                {
                    break;
                }
                offset += read;
            }

            if (offset != bytes.Length)
            {
                Array.Resize(ref bytes, offset);
            }
        }
        catch
        {
            readError = true;
            return false;
        }

        contentSha256 = Convert.ToHexString(SHA256.HashData(bytes));
        var text = Encoding.UTF8.GetString(bytes);

        foreach (var rawLine in text.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            var line = rawLine.TrimStart('\uFEFF').TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("#HttpOnly_", StringComparison.Ordinal))
            {
                line = line.Substring("#HttpOnly_".Length);
            }
            else if (line.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            var parts = line.Split('\t');
            if (parts.Length < 7)
            {
                continue;
            }

            var name = parts[5].Trim();
            var value = parts[6].TrimEnd('\r');
            if (name.Length == 0 || string.IsNullOrWhiteSpace(value) || value.Equals("deleted", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var expiration = ParseExpirationSeconds(parts[4]);

            entries.Add(new CookieEntry
            {
                Domain = parts[0].Trim(),
                IncludeSubdomains = parts[1].Trim().Equals("TRUE", StringComparison.OrdinalIgnoreCase),
                Path = string.IsNullOrWhiteSpace(parts[2]) ? "/" : parts[2].Trim(),
                Secure = parts[3].Trim().Equals("TRUE", StringComparison.OrdinalIgnoreCase),
                Expiration = expiration,
                Name = name,
                Value = value
            });
        }

        return true;
    }

    public static CookiesStatusInfo GetCookiesStatus(string? path = null)
    {
        var targetPath = string.IsNullOrEmpty(path) ? Helpers.GetDefaultCookiesPath() : path;
        var info = new CookiesStatusInfo
        {
            FilePath = targetPath
        };

        if (!File.Exists(targetPath))
        {
            info.Exists = false;
            return info;
        }

        try
        {
            var fileInfo = new FileInfo(targetPath);
            info.Exists = true;
            info.FileSizeBytes = fileInfo.Length;
            info.LastModified = fileInfo.LastWriteTime;

            if (!TryParseNetscapeFile(targetPath, out var parsed, out _, out var tooLarge, out var readError))
            {
                if (readError && !tooLarge)
                {
                    info.Exists = false;
                }
                return info;
            }

            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var detected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in parsed)
            {
                if (IsYouTubeSessionDomain(entry.Domain) &&
                    !IsCookieExpired(entry, nowUnix) &&
                    AuthCookieKeys.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
                {
                    detected.Add(entry.Name);
                }
            }

            info.EstimatedCookieCount = parsed.Count;
            info.DetectedAuthKeys = detected.ToList();
            info.HasYouTubeAuthCookies = detected.Count > 0;
        }
        catch
        {
            info.Exists = false;
        }

        return info;
    }

    public static async Task<(bool Success, string Message)> ExtractCookiesFromBrowserAsync(
        string browser,
        string targetPath,
        bool asJson = false,
        Action<string>? logger = null)
    {
        return await Task.Run(async () =>
        {
            try
            {
                var exe = BinaryManager.GetYtDlpPath();
                if (!File.Exists(exe))
                {
                    return (false, "No se encontró el ejecutable yt-dlp en el sistema.");
                }

                if (!IsAllowedBrowser(browser))
                {
                    return (false, "Debes seleccionar un navegador válido.");
                }

                var dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var tempCookiesTxt = Path.Combine(Helpers.GetAppDataDir(), $"temp_extracted_cookies_{Guid.NewGuid():N}.txt");
                try
                {
                    if (File.Exists(tempCookiesTxt))
                    {
                        try { File.Delete(tempCookiesTxt); } catch { }
                    }

                    logger?.Invoke($"[COOKIES] Extrayendo cookies desde {browser}...");

                    var args = new List<string>
                    {
                        "--ignore-config",
                        "--cookies-from-browser",
                        browser.ToLower(),
                        "--cookies",
                        tempCookiesTxt,
                        "--skip-download",
                        "--no-warnings",
                        "--",
                        "https://www.youtube.com/robots.txt"
                    };

                    var runResult = await ProcessRunner.RunAsync(exe, args, timeoutMs: 45000);
                    var combinedErr = $"{runResult.StandardOutput}\n{runResult.StandardError}";

                    if (combinedErr.Contains("DPAPI", StringComparison.OrdinalIgnoreCase) ||
                        combinedErr.Contains("Failed to decrypt", StringComparison.OrdinalIgnoreCase))
                    {
                        logger?.Invoke("[COOKIES] El navegador tiene protección de cifrado DPAPI activa.");
                        return (false, $"El navegador '{browser}' bloquea el acceso directo por protección de cifrado DPAPI de Windows.\n\n" +
                                       "Te recomendamos usar la Vía 2 (Asistente con la extensión 'Get cookies.txt LOCALLY' en youtube.com/robots.txt) " +
                                       "para obtener tus cookies en un clic sin este bloqueo.");
                    }

                    if (!File.Exists(tempCookiesTxt) || new FileInfo(tempCookiesTxt).Length == 0)
                    {
                        return (false, $"No se pudieron extraer cookies desde {browser}. Asegúrate de cerrar el navegador o de que hayas iniciado sesión en YouTube.");
                    }

                    var rawNetscape = File.ReadAllText(tempCookiesTxt, Encoding.UTF8);
                    var filteredNetscape = FilterAllowedDomainsNetscape(rawNetscape);

                    if (CountNetscapeEntries(filteredNetscape) == 0)
                    {
                        return (false, $"No se encontraron cookies válidas de YouTube/Google en {browser}. Asegúrate de haber iniciado sesión en YouTube.");
                    }

                    if (asJson)
                    {
                        var jsonContent = NetscapeToJson(filteredNetscape);
                        var jsonPath = Path.ChangeExtension(targetPath, ".json");
                        WriteAllTextAtomic(jsonPath, jsonContent);
                    }
                    else
                    {
                        DeleteResidualJsonIfExists(targetPath);
                    }

                    WriteAllTextAtomic(targetPath, filteredNetscape);

                    var status = GetCookiesStatus(targetPath);
                    var authNote = status.HasYouTubeAuthCookies
                        ? " (Sesión de YouTube verificada correctamente)"
                        : " (Advertencia: No se detectaron tokens de sesión; asegúrate de haber iniciado sesión en YouTube en dicho navegador)";

                    logger?.Invoke($"[COOKIES] Cookies extraídas con éxito: {status.EstimatedCookieCount} cookies guardadas.");
                    return (true, $"¡Cookies extraídas y guardadas exitosamente desde {browser}! {status.EstimatedCookieCount} cookies registradas{authNote}.");
                }
                finally
                {
                    try { if (File.Exists(tempCookiesTxt)) File.Delete(tempCookiesTxt); } catch { }
                }
            }
            catch (Exception ex)
            {
                logger?.Invoke($"[COOKIES] Error al extraer: {ex.Message}");
                return (false, $"Error al extraer cookies: {ex.Message}");
            }
        });
    }

    public static async Task<(bool Success, string Message, int Count)> SaveCookiesFromTextAsync(
        string rawText,
        string targetPath,
        bool asJson = false)
    {
        return await Task.Run(() =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(rawText))
                {
                    return (false, "El texto de cookies está vacío.", 0);
                }

                var trimmed = rawText.TrimStart('\uFEFF').Trim();
                string netscapeContent;

                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    // Formato JSON (EditThisCookie o Cookie-Editor)
                    netscapeContent = JsonToNetscape(trimmed);
                }
                else
                {
                    // Formato Netscape
                    netscapeContent = EnsureNetscapeHeader(trimmed);
                }

                netscapeContent = FilterAllowedDomainsNetscape(netscapeContent);
                var entryCount = CountNetscapeEntries(netscapeContent);
                if (entryCount == 0)
                {
                    return (false, "El contenido proporcionado no contiene entradas de cookies válidas en formato Netscape o JSON. No se modificó el archivo existente.", 0);
                }

                WriteAllTextAtomic(targetPath, netscapeContent);

                if (asJson)
                {
                    var jsonPath = Path.ChangeExtension(targetPath, ".json");
                    var jsonContent = NetscapeToJson(netscapeContent);
                    WriteAllTextAtomic(jsonPath, jsonContent);
                }
                else
                {
                    DeleteResidualJsonIfExists(targetPath);
                }

                var status = GetCookiesStatus(targetPath);

                var authNote = status.HasYouTubeAuthCookies
                    ? " (Tokens de sesión de YouTube detectados: " + string.Join(", ", status.DetectedAuthKeys) + ")"
                    : " (Aviso: No se encontraron tokens de autenticación explícitos como SID o LOGIN_INFO)";

                return (true, $"Cookies guardadas correctamente. Se identificaron {status.EstimatedCookieCount} cookies{authNote}.", status.EstimatedCookieCount);
            }
            catch (Exception ex)
            {
                return (false, $"Error al procesar y guardar cookies: {ex.Message}", 0);
            }
        });
    }

    public static async Task<(bool Success, string Message)> ExportCookiesAsync(
        string sourcePath,
        string destinationPath,
        bool asJson = false)
    {
        return await Task.Run(() =>
        {
            try
            {
                if (!File.Exists(sourcePath))
                {
                    return (false, "No existe el archivo de cookies de origen para exportar.");
                }

                if (new FileInfo(sourcePath).Length > MaxCookieFileBytes)
                {
                    return (false, "El archivo de cookies supera el tamaño máximo permitido (20 MB).");
                }

                var content = File.ReadAllText(sourcePath, Encoding.UTF8);
                var destDir = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                {
                    Directory.CreateDirectory(destDir);
                }

                if (asJson || destinationPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    var jsonContent = NetscapeToJson(content);
                    WriteAllTextAtomic(destinationPath, jsonContent);
                }
                else
                {
                    WriteAllTextAtomic(destinationPath, content);
                }

                return (true, $"Archivo de cookies exportado con éxito a:\n{destinationPath}");
            }
            catch (Exception ex)
            {
                return (false, $"Error al exportar cookies: {ex.Message}");
            }
        });
    }

    public static async Task<(bool Success, string Message)> ImportCookiesAsync(
        string sourcePath,
        string destinationPath)
    {
        return await Task.Run(() =>
        {
            try
            {
                if (!File.Exists(sourcePath))
                {
                    return (false, "El archivo seleccionado no existe.");
                }

                if (new FileInfo(sourcePath).Length > MaxCookieFileBytes)
                {
                    return (false, "El archivo de cookies supera el tamaño máximo permitido (20 MB).");
                }

                var content = File.ReadAllText(sourcePath, Encoding.UTF8);
                var trimmed = content.TrimStart('\uFEFF').Trim();
                string netscapeContent;

                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    netscapeContent = JsonToNetscape(trimmed);
                }
                else
                {
                    netscapeContent = EnsureNetscapeHeader(trimmed);
                }

                netscapeContent = FilterAllowedDomainsNetscape(netscapeContent);
                var entryCount = CountNetscapeEntries(netscapeContent);
                if (entryCount == 0)
                {
                    return (false, "El archivo importado no contiene cookies válidas en formato Netscape o JSON. No se modificó el archivo existente.");
                }

                WriteAllTextAtomic(destinationPath, netscapeContent);
                var residualJson = Path.ChangeExtension(destinationPath, ".json");
                if (!string.Equals(Path.GetFullPath(residualJson), Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase))
                {
                    DeleteResidualJsonIfExists(destinationPath);
                }

                var status = GetCookiesStatus(destinationPath);
                return (true, $"Cookies importadas correctamente: {status.EstimatedCookieCount} entradas registradas.");
            }
            catch (Exception ex)
            {
                return (false, $"Error al importar cookies: {Helpers.SanitizeLogMessage(ex.Message)}");
            }
        });
    }

    public static void PurgeStaleTempCookieFiles(string? directory = null)
    {
        try
        {
            var dir = string.IsNullOrWhiteSpace(directory) ? Helpers.GetAppDataDir() : directory;
            if (!Directory.Exists(dir)) return;

            var patterns = new[] { "temp_extracted_cookies_*.txt", "cookies.txt.*.tmp" };
            foreach (var pattern in patterns)
            {
                foreach (var file in Directory.EnumerateFiles(dir, pattern))
                {
                    try
                    {
                        var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(file);
                        if (age > TimeSpan.FromMinutes(10))
                        {
                            File.Delete(file);
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }
    }

    public static string NetscapeToJson(string netscapeText)
    {
        var entries = new List<CookieEntry>();
        var lines = netscapeText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("#") && !trimmed.StartsWith("#HttpOnly_")) continue;

            string lineToParse = trimmed;
            if (lineToParse.StartsWith("#HttpOnly_"))
            {
                lineToParse = lineToParse.Substring("#HttpOnly_".Length);
            }

            var parts = lineToParse.Split('\t');
            if (parts.Length >= 7)
            {
                var exp = Math.Max(0, ParseExpirationSeconds(parts[4]));
                entries.Add(new CookieEntry
                {
                    Domain = parts[0],
                    IncludeSubdomains = parts[1].Equals("TRUE", StringComparison.OrdinalIgnoreCase),
                    Path = parts[2],
                    Secure = parts[3].Equals("TRUE", StringComparison.OrdinalIgnoreCase),
                    Expiration = exp,
                    Name = parts[5],
                    Value = parts[6]
                });
            }
        }

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };
        return JsonSerializer.Serialize(entries, options);
    }

    public static string JsonToNetscape(string jsonText)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Netscape HTTP Cookie File");
        sb.AppendLine("# http://curl.haxx.se/rfc/cookie_spec.html");
        sb.AppendLine("# Converted by Cazador YTM");
        sb.AppendLine();

        using var doc = JsonDocument.Parse(jsonText.TrimStart('\uFEFF'));
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return sb.ToString();
        }

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var domain = SanitizeNetscapeField(GetJsonString(item, "domain"));
            var path = SanitizeNetscapeField(GetJsonString(item, "path"));
            if (string.IsNullOrEmpty(path)) path = "/";
            var secure = GetJsonBool(item, "secure");
            var name = SanitizeNetscapeField(GetJsonString(item, "name"));
            var val = SanitizeNetscapeField(GetJsonString(item, "value"));

            if (string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(val))
            {
                continue;
            }

            var exp = GetJsonExpiration(item);
            bool includeSubdomains = domain.StartsWith(".", StringComparison.Ordinal);
            string secStr = secure ? "TRUE" : "FALSE";
            string subStr = includeSubdomains ? "TRUE" : "FALSE";

            sb.AppendLine($"{domain}\t{subStr}\t{path}\t{secStr}\t{exp}\t{name}\t{val}");
        }

        return sb.ToString();
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string GetJsonString(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var el))
        {
            return string.Empty;
        }

        return el.ValueKind == JsonValueKind.String ? el.GetString() ?? string.Empty : string.Empty;
    }

    private static bool GetJsonBool(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var el))
        {
            return false;
        }

        return el.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => bool.TryParse(el.GetString(), out var b) && b,
            _ => false
        };
    }

    private static long GetJsonExpiration(JsonElement obj)
    {
        if (TryGetPropertyIgnoreCase(obj, "expirationDate", out var ed))
        {
            return ReadExpirationElement(ed);
        }

        if (TryGetPropertyIgnoreCase(obj, "expiration", out var expProp))
        {
            return ReadExpirationElement(expProp);
        }

        return 0;
    }

    private static long ReadExpirationElement(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var d) && d >= 0 && !double.IsNaN(d) && !double.IsInfinity(d))
        {
            return d >= long.MaxValue ? long.MaxValue : (long)d;
        }

        if (el.ValueKind == JsonValueKind.String)
        {
            return Math.Max(0, ParseExpirationSeconds(el.GetString()));
        }

        return 0;
    }

    private static string SanitizeNetscapeField(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Replace("\r", string.Empty).Replace("\n", string.Empty).Replace("\t", string.Empty).Trim();
    }
}
