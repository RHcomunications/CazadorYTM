namespace CazadorYTM.Core.Services;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>
/// Categorías conocidas de errores de descarga producidos por yt-dlp o FFmpeg.
/// </summary>
public enum DownloadErrorCategory
{
    Unknown,
    VideoUnavailableOrPrivate,
    AgeOrLoginRequired,
    CookiesExpiredOrInvalid,
    NetworkError,
    FfmpegMissingOrError,
    DiskFullOrInvalidPath,
    YtDlpOutdated,
    GeoBlocked,
    Timeout
}

/// <summary>
/// Resultado clasificado de un fallo de descarga: mensaje comprensible para el usuario
/// más detalle técnico sanitizado (sin rutas locales ni cookies).
/// </summary>
public sealed record ClassifiedDownloadError(
    DownloadErrorCategory Category,
    string FriendlyMessage,
    string TechnicalDetail,
    int ExitCode);

/// <summary>
/// Clasifica la salida de error (stderr) de yt-dlp / FFmpeg y el código de salida
/// en mensajes claros en lenguaje natural con recomendación accionable y detalle técnico sanitizado.
/// </summary>
public static class DownloadErrorClassifier
{
    private static readonly Regex WindowsPathRegex = new(@"[A-Za-z]:\\(?:[^\\\r\n""'<>|:*?]+\\)*[^\\\r\n""'<>|:*?\s]*", RegexOptions.Compiled);
    private static readonly Regex UncPathRegex = new(@"\\\\[^\\\s""']+\\[^\r\n""']+", RegexOptions.Compiled);
    private static readonly Regex UserProfileSubpathRegex = new(@"<USERPROFILE>\\[^\s""']+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex UnixHomePathRegex = new(@"/(?:Users|home)/[^\s""']+", RegexOptions.Compiled);

    private static readonly string[] GeoBlockedPatterns =
    {
        "not available in your country",
        "uploader has not made this video available in your country",
        "blocked it in your country",
        "geo-restricted",
        "geo restricted",
        "not available in your region",
        "this video is not available from your location"
    };

    private static readonly string[] CookiesExpiredPatterns =
    {
        "cookies are no longer valid",
        "cookies have expired",
        "failed to decrypt",
        "dpapi",
        "could not copy chrome cookie database",
        "could not find chrome cookies",
        "cookie database",
        "http error 401",
        "unauthorized",
        "session expired",
        "authentication failed",
        "login_info",
        "sapisid"
    };

    private static readonly string[] AgeOrLoginPatterns =
    {
        "confirm your age",
        "age-restricted",
        "age restricted",
        "sign in to confirm",
        "sign in to view",
        "sign in to access",
        "login required",
        "requires authentication",
        "inicia sesión para confirmar"
    };

    private static readonly string[] VideoUnavailablePatterns =
    {
        "video unavailable",
        "this video is unavailable",
        "private video",
        "this video is private",
        "video has been removed",
        "account associated with this video has been terminated",
        "members-only content",
        "join this channel to get access",
        "http error 404",
        "404 not found",
        "copyright claim",
        "no se encontraron resultados"
    };

    private static readonly string[] FfmpegPatterns =
    {
        "ffmpeg not found",
        "ffprobe not found",
        "ffmpeg is not installed",
        "ffprobe and ffmpeg not found",
        "please install ffmpeg",
        "postprocessing: error",
        "ffmpeg exited with code",
        "error converting",
        "conversion failed",
        "invalid data found when processing input",
        "unable to find ffmpeg"
    };

    private static readonly string[] DiskOrPathPatterns =
    {
        "no space left on device",
        "errno 28",
        "winerror 112",
        "there is not enough space on the disk",
        "filename too long",
        "path too long",
        "file name too long",
        "errno 22",
        "winerror 123",
        "permission denied",
        "access is denied",
        "winerror 5",
        "read-only file system",
        "unable to open for writing",
        "cannot create file",
        "no such file or directory"
    };

    private static readonly string[] YtDlpOutdatedPatterns =
    {
        "unable to extract",
        "nsig extraction failed",
        "signature extraction failed",
        "please update yt-dlp",
        "requested format is not available",
        "http error 403",
        "403: forbidden",
        "sabr",
        "extractor error",
        "js challenge",
        "po_token",
        "unable to find video url"
    };

    private static readonly string[] NetworkPatterns =
    {
        "unable to download webpage",
        "temporary failure in name resolution",
        "getaddrinfo failed",
        "name or service not known",
        "failed to resolve",
        "connection timed out",
        "timed out",
        "connection reset",
        "connection refused",
        "network is unreachable",
        "remote end closed connection",
        "urlerror",
        "socket.timeout",
        "connectionerror",
        "ssl:",
        "proxyerror",
        "http error 502",
        "http error 503",
        "http error 504",
        "http error 429",
        "too many requests"
    };

    public static DownloadErrorCategory DetectCategory(string? stderr, int exitCode)
    {
        if (exitCode == -999)
        {
            return DownloadErrorCategory.Timeout;
        }

        if (string.IsNullOrWhiteSpace(stderr))
        {
            return DownloadErrorCategory.Unknown;
        }

        var lower = stderr.ToLowerInvariant();

        if (MatchesAny(lower, GeoBlockedPatterns))
            return DownloadErrorCategory.GeoBlocked;

        if (MatchesAny(lower, CookiesExpiredPatterns))
            return DownloadErrorCategory.CookiesExpiredOrInvalid;

        if (MatchesAny(lower, AgeOrLoginPatterns))
            return DownloadErrorCategory.AgeOrLoginRequired;

        var isSecondaryPostProcess404 =
            lower.Contains("http error 404", StringComparison.Ordinal) &&
            !lower.Contains("video unavailable", StringComparison.Ordinal) &&
            !lower.Contains("private video", StringComparison.Ordinal) &&
            (lower.Contains("thumbnail", StringComparison.Ordinal) ||
             lower.Contains("subtitle", StringComparison.Ordinal) ||
             lower.Contains("subtitles", StringComparison.Ordinal) ||
             lower.Contains("metadata", StringComparison.Ordinal));

        if (!isSecondaryPostProcess404 && MatchesAny(lower, VideoUnavailablePatterns))
            return DownloadErrorCategory.VideoUnavailableOrPrivate;

        if (MatchesAny(lower, FfmpegPatterns))
            return DownloadErrorCategory.FfmpegMissingOrError;

        if (MatchesAny(lower, DiskOrPathPatterns))
            return DownloadErrorCategory.DiskFullOrInvalidPath;

        if (MatchesAny(lower, YtDlpOutdatedPatterns))
            return DownloadErrorCategory.YtDlpOutdated;

        if (MatchesAny(lower, NetworkPatterns))
            return DownloadErrorCategory.NetworkError;

        return DownloadErrorCategory.Unknown;
    }

    public static ClassifiedDownloadError Classify(string? stderr, int exitCode, LocalizationService? loc = null)
    {
        loc ??= LocalizationService.Instance;
        var category = DetectCategory(stderr, exitCode);
        var technicalDetail = BuildSanitizedTechnicalDetail(stderr, exitCode, loc);

        var friendly = category switch
        {
            DownloadErrorCategory.VideoUnavailableOrPrivate => loc.Get(
                "DownloadErrUnavailable",
                "El video no está disponible, fue eliminado o es privado. Comprueba el enlace o elige otra pista."),
            DownloadErrorCategory.AgeOrLoginRequired => loc.Get(
                "DownloadErrAgeOrLogin",
                "YouTube exige iniciar sesión o confirmar la edad para esta pista. Conecta o renueva tus cookies en el Gestor de Cookies (Ctrl+K)."),
            DownloadErrorCategory.CookiesExpiredOrInvalid => loc.Get(
                "DownloadErrCookiesExpired",
                "Tus cookies de YouTube caducaron o no se pudieron leer. Renueva tus cookies en el Gestor de Cookies (Ctrl+K)."),
            DownloadErrorCategory.NetworkError => loc.Get(
                "DownloadErrNetwork",
                "No se pudo conectar con YouTube o la conexión se interrumpió. Revisa tu conexión a internet o proxy e inténtalo de nuevo."),
            DownloadErrorCategory.FfmpegMissingOrError => loc.Get(
                "DownloadErrFfmpeg",
                "Falta FFmpeg o falló la conversión de audio. Verifica o actualiza los motores en Preferencias → Herramientas."),
            DownloadErrorCategory.DiskFullOrInvalidPath => loc.Get(
                "DownloadErrDiskOrPath",
                "No se pudo guardar el archivo (disco lleno, sin permisos o carpeta inválida). Comprueba el espacio libre y la carpeta de destino."),
            DownloadErrorCategory.YtDlpOutdated => loc.Get(
                "DownloadErrYtDlpOutdated",
                "YouTube bloqueó la extracción o cambió su formato. Actualiza yt-dlp en Preferencias → Herramientas y vuelve a intentarlo."),
            DownloadErrorCategory.GeoBlocked => loc.Get(
                "DownloadErrGeoBlocked",
                "Esta pista tiene bloqueo regional y no está disponible en tu país."),
            DownloadErrorCategory.Timeout => loc.Get(
                "DownloadErrTimeout",
                "La descarga superó el tiempo máximo permitido y no se encontró un archivo válido en disco. Revisa el diagnóstico e inténtalo de nuevo."),
            _ => string.Format(
                loc.Get("DownloadErrUnknown", "No se pudo completar la descarga. Detalle técnico: {0}"),
                technicalDetail)
        };

        return new ClassifiedDownloadError(category, friendly, technicalDetail, exitCode);
    }

    public static string BuildSanitizedTechnicalDetail(string? rawStderr, int exitCode, LocalizationService? loc = null)
    {
        loc ??= LocalizationService.Instance;
        var excerpt = ExtractRelevantErrorExcerpt(rawStderr);
        var sanitized = SanitizeForDisplay(excerpt);

        var exitCodeText = string.Format(
            loc.Get("DownloadErrExitCodeFormat", "Código de salida: {0}"),
            exitCode);

        if (string.IsNullOrWhiteSpace(sanitized))
        {
            var noStderr = loc.Get("DownloadErrNoStderr", "Sin detalle adicional del motor.");
            return $"{noStderr} ({exitCodeText})";
        }

        return $"{sanitized} ({exitCodeText})";
    }

    public static string SanitizeForDisplay(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var result = UncPathRegex.Replace(text, "<ruta>");
        result = WindowsPathRegex.Replace(result, "<ruta>");
        result = UnixHomePathRegex.Replace(result, "<ruta>");
        result = DiagnosticReportService.SanitizeText(result);
        result = Helpers.SanitizeLogMessage(result);
        result = UserProfileSubpathRegex.Replace(result, "<ruta>");

        result = Regex.Replace(result, @"\s+", " ").Trim();
        if (result.Length > 360)
        {
            result = result[..360].TrimEnd() + "…";
        }

        return result;
    }

    private static string ExtractRelevantErrorExcerpt(string? rawStderr)
    {
        if (string.IsNullOrWhiteSpace(rawStderr))
        {
            return string.Empty;
        }

        var lines = rawStderr
            .Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        if (lines.Count == 0)
        {
            return string.Empty;
        }

        var errorLines = lines
            .Where(l =>
                l.Contains("ERROR:", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("error", StringComparison.OrdinalIgnoreCase))
            .TakeLast(4)
            .ToList();

        if (errorLines.Count > 0)
        {
            return string.Join(" | ", errorLines);
        }

        return string.Join(" | ", lines.TakeLast(4));
    }

    private static bool MatchesAny(string textLower, IEnumerable<string> patterns)
    {
        foreach (var pattern in patterns)
        {
            if (textLower.Contains(pattern, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }
}
