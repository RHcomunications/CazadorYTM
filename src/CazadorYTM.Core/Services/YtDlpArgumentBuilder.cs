namespace CazadorYTM.Core.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

public static class YtDlpArgumentBuilder
{
    public static void AppendCookieArgs(List<string> args, string? cookiesPath, string? cookiesBrowser)
    {
        if (!string.IsNullOrEmpty(cookiesPath) && File.Exists(cookiesPath))
        {
            args.Add("--cookies");
            args.Add(cookiesPath);
        }
        else if (CookieService.IsAllowedBrowser(cookiesBrowser))
        {
            args.Add("--cookies-from-browser");
            args.Add(cookiesBrowser!.ToLowerInvariant());
        }
    }
    public static List<string> Build(string formatType = "mp3", string bitrate = "320k", bool sponsorblock = false,
        string? cookiesBrowser = null, string? playlistItems = null, string? rawArgs = null,
        string? ffmpegLocation = null, string? proxy = null, bool normalize = false,
        bool embedLyrics = false, string? cookiesPath = null, string? playerClient = null,
        bool diagnosticVerbose = false, string? printFilePath = null)
    {
        var isWav = formatType.Equals("wav", StringComparison.OrdinalIgnoreCase);
        var args = new List<string>
        {
            "--ignore-config",
            "--concurrent-fragments", "5",
            "--embed-metadata",
            "--no-mtime",
            diagnosticVerbose ? "--verbose" : "--no-warnings",
            "--newline"
        };

        if (!string.IsNullOrWhiteSpace(printFilePath))
        {
            args.AddRange(new[] { "--print-to-file", "after_move:filepath", printFilePath });
        }

        if (!isWav)
        {
            args.Add("--embed-thumbnail");
            args.AddRange(new[] { "--convert-thumbnails", "jpg" });
        }

        foreach (var pattern in Constants.TitleCleaningPatterns)
        {
            args.AddRange(new[] { "--parse-metadata", $"title:{pattern}:" });
        }

        if (embedLyrics && SupportsEmbeddedSubtitles(formatType))
        {
            args.AddRange(new[] { "--embed-subs", "--write-subs", "--sub-langs", "es.*,en.*,-live_chat" });
        }

        if (!string.IsNullOrEmpty(ffmpegLocation))
        {
            args.AddRange(new[] { "--ffmpeg-location", ffmpegLocation });
        }

        if (sponsorblock)
        {
            args.AddRange(new[] { "--sponsorblock-remove", "sponsor,intro,outro,selfpromo,preview,filler,interaction,music_offtopic" });
        }

        AppendCookieArgs(args, cookiesPath, cookiesBrowser);

        if (!string.IsNullOrEmpty(playerClient))
        {
            args.AddRange(new[] { "--extractor-args", $"youtube:player_client={playerClient}" });
        }

        var baseDir = Helpers.GetBaseDir();
        var denoPath = BinaryManager.GetDenoPath(baseDir);
        if (!string.IsNullOrEmpty(denoPath))
        {
            args.AddRange(new[] { "--js-runtimes", $"deno:{denoPath}" });
        }

        if (!string.IsNullOrEmpty(proxy))
        {
            args.AddRange(new[] { "--proxy", proxy });
        }

        if (!string.IsNullOrEmpty(playlistItems))
        {
            args.AddRange(new[] { "-I", playlistItems });
        }

        if (new[] { "mp3", "flac", "m4a", "wav", "opus" }.Contains(formatType, StringComparer.OrdinalIgnoreCase))
        {
            args.AddRange(new[] { "-f", "bestaudio/best/ba/b" });
            args.AddRange(new[] { "-x", "--audio-format", formatType });
            if (Constants.SupportsBitrate(formatType))
            {
                args.AddRange(new[] { "--audio-quality", bitrate });
            }
            if (normalize)
            {
                args.AddRange(new[] { "--postprocessor-args", "ExtractAudio:-af loudnorm=I=-14:TP=-1.0:LRA=11" });
            }
        }
        else if (formatType.Equals("mp4", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(new[] { "-f", "bestvideo[ext=mp4]+bestaudio[ext=m4a]/best[ext=mp4]/bestvideo+bestaudio/best/bestaudio/b" });
            args.AddRange(new[] { "--merge-output-format", "mp4" });
            args.AddRange(new[] { "--recode-video", "mp4" });
        }

        if (!string.IsNullOrEmpty(rawArgs))
        {
            args.AddRange(SplitRawArgs(rawArgs));
        }

        return args;
    }

    /// <summary>
    /// Formatea los argumentos para log o diagnóstico ocultando la ruta/valor de cookies y credenciales de proxy.
    /// </summary>
    public static string FormatArgsForLog(IEnumerable<string> args)
    {
        var sanitized = new List<string>();
        var list = args.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var current = list[i];
            if (current.Equals("--cookies", StringComparison.OrdinalIgnoreCase) && i + 1 < list.Count)
            {
                sanitized.Add("--cookies");
                sanitized.Add("<redacted>");
                i++;
                continue;
            }
            if (current.StartsWith("--cookies=", StringComparison.OrdinalIgnoreCase))
            {
                sanitized.Add("--cookies=<redacted>");
                continue;
            }
            if (current.Equals("--proxy", StringComparison.OrdinalIgnoreCase) && i + 1 < list.Count)
            {
                sanitized.Add("--proxy");
                sanitized.Add(DiagnosticReportService.SanitizeText(list[i + 1]));
                i++;
                continue;
            }
            sanitized.Add(Helpers.SanitizeLogMessage(DiagnosticReportService.SanitizeText(current)));
        }

        return string.Join(" ", sanitized);
    }

    public static bool SupportsEmbeddedSubtitles(string? formatType) =>
        formatType is not null &&
        (formatType.Equals("mp4", StringComparison.OrdinalIgnoreCase) ||
         formatType.Equals("mkv", StringComparison.OrdinalIgnoreCase) ||
         formatType.Equals("webm", StringComparison.OrdinalIgnoreCase) ||
         formatType.Equals("m4a", StringComparison.OrdinalIgnoreCase));

    private static readonly HashSet<string> BlockedRawOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--", "--config-location", "--config-locations", "--exec", "--exec-before-download",
        "--batch-file", "-a", "--load-info-json", "--cookies", "--cookies-from-browser",
        "--output", "-o", "--paths", "-P", "--print-to-file",
        "--username", "-u", "--password", "-p", "--video-password", "--netrc", "--netrc-cmd",
        "--client-certificate", "--ca-certificate", "--no-check-certificate", "--no-check-certificates", "--proxy",
        "--downloader", "--external-downloader", "--downloader-args",
        "--postprocessor-args", "--ppa", "--ffmpeg-location", "--js-runtimes",
        "--print-traffic", "--verbose", "-v", "--write-pages", "--dump-pages",
        "--update", "--update-to", "--plugin-dirs", "--alias", "--add-header", "--add-headers",
        "--dump-json", "-j", "-O", "--print",
        "--parse-metadata", "--replace-in-metadata", "--write-info-json", "--extractor-args"
    };

    private static readonly string[] BlockedLongOptionPrefixes =
    {
        "--exec", "--config", "--batch", "--load-info", "--cookie",
        "--output", "--path", "--print", "--user", "--pass", "--video-pass",
        "--netrc", "--client-cert", "--ca-cert", "--no-check-cert", "--proxy",
        "--downloader", "--external-downloader", "--postprocessor-args", "--ppa",
        "--ffmpeg-loc", "--js-runtime", "--verbose", "--write-page", "--dump-",
        "--update", "--plugin", "--alias", "--add-header",
        "--parse-metadata", "--replace-in-metadata", "--write-info-json", "--extractor-arg"
    };

    private static List<string> SplitRawArgs(string rawArgs)
    {
        if (rawArgs.Length > 4096)
        {
            throw new ArgumentException("Los argumentos adicionales superan el límite permitido.", nameof(rawArgs));
        }

        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        foreach (var ch in rawArgs)
        {
            if (ch == '"') { inQuotes = !inQuotes; }
            else if (ch == ' ' && !inQuotes)
            {
                if (current.Length > 0) { result.Add(current.ToString()); current.Clear(); }
            }
            else { current.Append(ch); }
        }
        if (current.Length > 0) result.Add(current.ToString());

        for (var idx = 0; idx < result.Count; idx++)
        {
            var arg = result[idx];
            var option = arg.Split('=', 2)[0];
            if (BlockedRawOptions.Contains(option) ||
                (option.StartsWith("--", StringComparison.Ordinal) &&
                 BlockedLongOptionPrefixes.Any(p => option.StartsWith(p, StringComparison.OrdinalIgnoreCase))))
            {
                throw new ArgumentException($"El argumento adicional '{option}' no está permitido.", nameof(rawArgs));
            }

            if (arg.Length > 1 && arg[0] == '-' && arg[1] != '-')
            {
                for (var i = 1; i < arg.Length; i++)
                {
                    if (arg[i] is 'o' or 'P' or 'u' or 'p' or 'a' or 'v' or 'j' or 'O')
                    {
                        throw new ArgumentException($"El argumento adicional '-{arg[i]}' no está permitido.", nameof(rawArgs));
                    }
                }
            }
        }

        return result;
    }
}
