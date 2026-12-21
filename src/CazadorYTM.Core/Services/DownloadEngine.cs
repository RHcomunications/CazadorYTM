namespace CazadorYTM.Core.Services;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public static class DownloadEngine
{
    public delegate int DownloadOperation(CancellationToken? cancelEvent, Action<string>? loggerCallback, Action<Dictionary<string, string>>? progressCallback);

    private static readonly Regex AnsiEscapeRegex = new(@"\x1b\[[0-9;]*[a-zA-ZK]|\x1b\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);
    private static readonly Regex DetailRegex = new(@"\[download\]\s+(\d+(?:\.\d+)?)%\s+of\s+(\S+)\s+at\s+(\S+)\s+ETA\s+(\S+)", RegexOptions.Compiled);
    private static readonly Regex DestRegex = new(@"Destination:\s*""?([^""\n]+)""?", RegexOptions.Compiled);
    private static readonly Regex AlreadyDownloadedRegex = new(@"\[download\]\s+""?([^""\n]+?)""?\s+has already been downloaded", RegexOptions.Compiled);
    private static readonly Regex MergingRegex = new(@"(?:\[Merger\]\s+)?Merging formats into\s+""?([^""\n]+)""?", RegexOptions.Compiled);
    private static readonly Regex AddingThumbnailRegex = new(@"Adding thumbnail to\s*""?([^""\n]+)""?", RegexOptions.Compiled);
    private static readonly Regex MoveFilesRegex = new(@"Moving file\s+""?[^""\n]+""?\s+to\s+""?([^""\n]+)""?", RegexOptions.Compiled);
    private const int DownloadTimeoutMs = 2 * 60 * 60 * 1000;

    public static string? TryExtractFilePathFromLine(string? cleanLine)
    {
        if (string.IsNullOrWhiteSpace(cleanLine)) return null;

        if (cleanLine.StartsWith("[download]", StringComparison.OrdinalIgnoreCase))
        {
            if (cleanLine.Contains("Destination:", StringComparison.OrdinalIgnoreCase))
            {
                var mDest = DestRegex.Match(cleanLine);
                if (mDest.Success) return mDest.Groups[1].Value.Trim();
            }
            else if (cleanLine.Contains("has already been downloaded", StringComparison.OrdinalIgnoreCase))
            {
                var mAlready = AlreadyDownloadedRegex.Match(cleanLine);
                if (mAlready.Success) return mAlready.Groups[1].Value.Trim();
            }
        }
        else if (cleanLine.StartsWith("[Merger]", StringComparison.OrdinalIgnoreCase))
        {
            var mMerge = MergingRegex.Match(cleanLine);
            if (mMerge.Success) return mMerge.Groups[1].Value.Trim();
        }
        else if (cleanLine.StartsWith("[EmbedThumbnail]", StringComparison.OrdinalIgnoreCase))
        {
            var mThumb = AddingThumbnailRegex.Match(cleanLine);
            if (mThumb.Success) return mThumb.Groups[1].Value.Trim();
        }
        else if (cleanLine.StartsWith("[ExtractAudio]", StringComparison.OrdinalIgnoreCase) ||
                 cleanLine.StartsWith("[ModifyChapters]", StringComparison.OrdinalIgnoreCase))
        {
            var mDest = DestRegex.Match(cleanLine);
            if (mDest.Success) return mDest.Groups[1].Value.Trim();
        }
        else if (cleanLine.StartsWith("[MoveFiles]", StringComparison.OrdinalIgnoreCase))
        {
            var mMove = MoveFilesRegex.Match(cleanLine);
            if (mMove.Success) return mMove.Groups[1].Value.Trim();
        }

        return null;
    }

    private static readonly string[] NonRetryablePatterns =
    {
        "http error 404", "404 not found", "video unavailable",
        "private video", "this video is private", "confirm your age",
        "sign in to confirm", "members-only", "join this channel",
        "not available in your country", "geo-restricted",
        "failed to decrypt with dpapi", "could not copy chrome cookie database"
    };

    public static (int EffectiveExitCode, string ResolvedFilePath, bool RecoveredFromNonFatalExit) ResolveDownloadOutcome(
        int exitCode,
        string? finalFilepath,
        string outputTemplate,
        string? formatType,
        bool nonRetryableFound,
        Func<string, bool>? mediaIntegrityValidator = null)
    {
        var candidate = string.IsNullOrWhiteSpace(finalFilepath) ? outputTemplate : finalFilepath.Trim();

        if (!string.IsNullOrWhiteSpace(candidate) &&
            !File.Exists(candidate) &&
            !string.IsNullOrWhiteSpace(finalFilepath) &&
            !string.IsNullOrWhiteSpace(formatType))
        {
            var candidateWithExt = Path.ChangeExtension(finalFilepath.Trim(), "." + formatType.ToLowerInvariant());
            if (File.Exists(candidateWithExt))
            {
                candidate = candidateWithExt;
            }
        }

        static bool IsUsableOutputFile(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.Contains("%(", StringComparison.Ordinal)) return false;
            var ext = Path.GetExtension(path);
            if (ext.Equals(".part", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".ytdl", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!File.Exists(path) || File.Exists(path + ".part")) return false;
            try
            {
                return new FileInfo(path).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        if (exitCode == 0)
        {
            return IsUsableOutputFile(candidate)
                ? (0, candidate, false)
                : (1, string.Empty, false);
        }

        if (!nonRetryableFound && IsUsableOutputFile(candidate))
        {
            var validator = mediaIntegrityValidator ?? (path =>
            {
                var ffmpegDir = BinaryManager.FindFfmpegPath(Helpers.GetBaseDir());
                if (!string.IsNullOrEmpty(ffmpegDir))
                {
                    var ffprobeExe = Path.Combine(ffmpegDir, Environment.OSVersion.Platform == PlatformID.Win32NT ? "ffprobe.exe" : "ffprobe");
                    if (File.Exists(ffprobeExe))
                    {
                        return FileVerifier.VerificarArchivo(ffprobeExe, path, deepVerify: false).Ok;
                    }
                }

                return new FileInfo(path).Length > 1024;
            });

            if (validator(candidate))
            {
                return (0, candidate, true);
            }
        }

        return (exitCode, string.Empty, false);
    }

    public static void CleanupTempFiles(string directory = ".", string? prefix = null) =>
        CleanupTempFiles(directory, prefix != null ? new[] { prefix } : null);

    public static void CleanupTempFiles(string directory, IEnumerable<string>? prefixes)
    {
        var prefixList = prefixes?
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var patterns = new[]
        {
            "*.live_chat.json", "*.live_chat.json.part", "*.live_chat.json.part-Frag*",
            "*.json.part", "*.part", "*.vtt", "*.meta",
            "_ERRORES_DE_DESCARGA.txt"
        };

        foreach (var pattern in patterns)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories))
                {
                    if (prefixList != null && prefixList.Count > 0)
                    {
                        var fileName = Path.GetFileName(file);
                        var withoutPart = fileName.Split(new[] { ".part" }, StringSplitOptions.None)[0];
                        var cleanName = Regex.Replace(withoutPart, @"\.f\d+.*$", string.Empty, RegexOptions.IgnoreCase);
                        if (!prefixList.Any(p => MatchesPrefix(cleanName, p))) continue;
                    }
                    try { File.Delete(file); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (DirectoryNotFoundException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static bool MatchesPrefix(string cleanName, string prefix) =>
        cleanName.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
        (cleanName.Length > prefix.Length &&
         cleanName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
         !char.IsLetterOrDigit(cleanName[prefix.Length]));

    public static bool TrimSilenceFfmpeg(string filepath, string? ffmpegLoc = null,
        CancellationToken? cancelEvent = null, string? bitrate = null)
    {
        CheckCancelled(cancelEvent);
        if (string.IsNullOrEmpty(filepath) || !File.Exists(filepath))
            return false;

        if (string.IsNullOrEmpty(ffmpegLoc))
            ffmpegLoc = BinaryManager.FindFfmpegPath(Helpers.GetBaseDir());
        if (string.IsNullOrEmpty(ffmpegLoc))
            return false;

        var ffmpegExe = Path.Combine(ffmpegLoc, Environment.OSVersion.Platform == PlatformID.Win32NT ? "ffmpeg.exe" : "ffmpeg");
        if (!File.Exists(ffmpegExe))
            return false;

        var tempFilepath = filepath + ".tmp_silence" + Path.GetExtension(filepath);

        var ext = Path.GetExtension(filepath).ToLowerInvariant();
        var qualityArgs = new List<string>();
        if (ext == ".mp3")
            qualityArgs.AddRange(new[] { "-codec:a", "libmp3lame", "-b:a", bitrate ?? "320k" });
        else if (ext == ".flac")
            qualityArgs.AddRange(new[] { "-codec:a", "flac" });
        else if (ext == ".wav")
            qualityArgs.AddRange(new[] { "-codec:a", "pcm_s16le" });
        else if (ext == ".m4a")
            qualityArgs.AddRange(new[] { "-codec:a", "aac", "-b:a", bitrate ?? "256k" });
        else if (ext == ".opus")
            qualityArgs.AddRange(new[] { "-codec:a", "libopus", "-b:a", bitrate ?? "190k" });
        else
            qualityArgs.AddRange(bitrate != null ? new[] { "-b:a", bitrate } : new[] { "-q:a", "0" });

        var args = new List<string>
        {
            "-y", "-v", "error", "-i", filepath,
            "-af", "silenceremove=start_threshold=-50dB:start_duration=0.5:stop_threshold=-50dB:stop_duration=0.5:stop_periods=-1"
        };
        args.AddRange(qualityArgs);
        args.Add(tempFilepath);

        var fileSizeMb = new FileInfo(filepath).Length / (1024.0 * 1024.0);
        var dynamicTimeout = Math.Max(60, (int)(fileSizeMb * 15) + 30);

        try
        {
            CheckCancelled(cancelEvent);
            var result = ProcessRunner.RunAsync(
                ffmpegExe,
                args,
                timeoutMs: dynamicTimeout * 1000,
                cancellationToken: cancelEvent ?? CancellationToken.None).GetAwaiter().GetResult();

            CheckCancelled(cancelEvent);

            if (result.Success && File.Exists(tempFilepath) && new FileInfo(tempFilepath).Length > 0)
            {
                BinaryUpdateHelpers.SafeReplaceFile(tempFilepath, filepath);
                return true;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DownloadEngine.TrimSilenceFfmpeg] {ex.Message}");
        }
        finally
        {
            if (File.Exists(tempFilepath))
            {
                try { File.Delete(tempFilepath); }
                catch (IOException) { }
            }
        }

        return false;
    }

    private static void CheckCancelled(CancellationToken? cancelEvent)
    {
        if (cancelEvent.HasValue && cancelEvent.Value.IsCancellationRequested)
            throw new DownloadCancelled("Descarga cancelada por el usuario.");
    }

    public static int DownloadUrl(string url, string outputTemplate, string formatType = "mp3", string bitrate = "320k",
        bool sponsorblock = false, string? cookiesBrowser = null, string? playlistItems = null,
        string? rawArgs = null, Action<string>? loggerCallback = null,
        Action<Dictionary<string, string>>? progressCallback = null,
        string? ffmpegLocation = null, string? proxy = null, bool normalize = false,
        bool embedLyrics = false, CancellationToken? cancelEvent = null,
        bool trimSilence = false, bool lyricsApiFallback = true, string? cookiesPath = null)
    {
        return DownloadUrlCore(url, outputTemplate, formatType, bitrate, sponsorblock, cookiesBrowser,
            playlistItems, rawArgs, loggerCallback, progressCallback, ffmpegLocation, proxy,
            normalize, embedLyrics, cancelEvent, trimSilence, lyricsApiFallback, cookiesPath, out _, out _);
    }

    private static int DownloadUrlCore(string url, string outputTemplate, string formatType, string bitrate,
        bool sponsorblock, string? cookiesBrowser, string? playlistItems,
        string? rawArgs, Action<string>? loggerCallback,
        Action<Dictionary<string, string>>? progressCallback,
        string? ffmpegLocation, string? proxy, bool normalize,
        bool embedLyrics, CancellationToken? cancelEvent,
        bool trimSilence, bool lyricsApiFallback, string? cookiesPath,
        out string resolvedFilePath, out string capturedStderr)
    {
        resolvedFilePath = string.Empty;
        capturedStderr = string.Empty;
        CheckCancelled(cancelEvent);

        var exe = BinaryManager.GetYtDlpPath();
        if (string.IsNullOrEmpty(exe))
        {
            throw new InvalidOperationException("No se encontró yt-dlp.");
        }

        var args = YtDlpArgumentBuilder.Build(formatType, bitrate, sponsorblock, cookiesBrowser,
            playlistItems, rawArgs, ffmpegLocation, proxy, normalize, embedLyrics,
            cookiesPath: cookiesPath);

        args.Add("-o");
        args.Add(outputTemplate);
        args.Add("--no-playlist");
        args.Add("--");
        args.Add(url);

        var finalFilepath = string.Empty;
        var lastLogPct = -10;
        var nonRetryableFound = false;
        var lastErrorLine = string.Empty;
        var stderrLines = new List<string>();
        var lineLock = new object();
        double lastDispatchedPct = -1;

        void CaptureErrorLine(string cleanLine)
        {
            if (stderrLines.Count >= 30)
            {
                stderrLines.RemoveAt(0);
            }
            stderrLines.Add(cleanLine);
        }

        void ProcessLineCore(string? line, bool isStderr)
        {
            if (string.IsNullOrEmpty(line)) return;

            var cleanLine = AnsiEscapeRegex.Replace(line, "").Trim();
            if (string.IsNullOrEmpty(cleanLine)) return;

            Dictionary<string, string>? progressSnapshot = null;
            string? logMessage = null;

            lock (lineLock)
            {
                if (isStderr || cleanLine.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                {
                    CaptureErrorLine(cleanLine);
                }

                var extracted = TryExtractFilePathFromLine(cleanLine);
                if (!string.IsNullOrEmpty(extracted))
                {
                    finalFilepath = extracted;
                }

                if (cleanLine.StartsWith("[download]", StringComparison.OrdinalIgnoreCase))
                {
                    if (!cleanLine.Contains("Destination:", StringComparison.OrdinalIgnoreCase) &&
                        !cleanLine.Contains("has already been downloaded", StringComparison.OrdinalIgnoreCase))
                    {
                        var mDetail = DetailRegex.Match(cleanLine);
                        if (mDetail.Success && float.TryParse(mDetail.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pct))
                        {
                            var size = mDetail.Groups[2].Value;
                            var speed = mDetail.Groups[3].Value;
                            var eta = mDetail.Groups[4].Value;

                            if (Math.Abs(pct - lastDispatchedPct) >= 1.0 || pct >= 100.0)
                            {
                                lastDispatchedPct = pct;
                                if (progressCallback != null)
                                {
                                    progressSnapshot = new Dictionary<string, string>(4)
                                    {
                                        ["percent"] = pct.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                                        ["speed"] = speed,
                                        ["eta"] = eta,
                                        ["size"] = size
                                    };
                                }
                            }

                            if (pct >= lastLogPct + 10 || pct >= 100)
                            {
                                lastLogPct = (int)(pct / 10) * 10;
                                logMessage = Helpers.SanitizeLogMessage($"[SISTEMA] Descargando: {pct:F1}% de {size} a {speed} (Restan {eta})");
                            }
                        }
                    }
                }
                else
                {
                    if (NonRetryablePatterns.Any(p => cleanLine.Contains(p, StringComparison.OrdinalIgnoreCase)))
                    {
                        nonRetryableFound = true;
                        lastErrorLine = cleanLine;
                    }

                    logMessage = Helpers.SanitizeLogMessage($"[yt-dlp] {cleanLine}");
                }
            }

            if (progressSnapshot != null)
            {
                progressCallback?.Invoke(progressSnapshot);
            }

            if (logMessage != null)
            {
                loggerCallback?.Invoke(logMessage);
            }
        }

        var runResult = ProcessRunner.RunAsync(
            exe,
            args,
            timeoutMs: DownloadTimeoutMs,
            cancellationToken: cancelEvent ?? CancellationToken.None,
            outputLineCallback: line => ProcessLineCore(line, isStderr: false),
            errorLineCallback: line => ProcessLineCore(line, isStderr: true)).GetAwaiter().GetResult();

        lock (lineLock)
        {
            if (stderrLines.Count > 0)
            {
                capturedStderr = string.Join("\n", stderrLines);
            }
            else if (!string.IsNullOrWhiteSpace(runResult.StandardError))
            {
                capturedStderr = runResult.StandardError;
            }
        }

        if (runResult.Canceled)
        {
            throw new DownloadCancelled("Descarga cancelada por el usuario.");
        }

        if (runResult.TimedOut)
        {
            loggerCallback?.Invoke("[AVISO] La descarga superó el tiempo máximo permitido y fue detenida.");
        }

        if (progressCallback != null && !runResult.TimedOut)
        {
            progressCallback(new Dictionary<string, string> { { "status", "finished" } });
        }

        var retCode = runResult.ExitCode;

        if (!runResult.TimedOut)
        {
            var outcome = ResolveDownloadOutcome(retCode, finalFilepath, outputTemplate, formatType, nonRetryableFound);
            if (outcome.RecoveredFromNonFatalExit)
            {
                loggerCallback?.Invoke($"[AVISO] yt-dlp finalizó con código {retCode} tras una advertencia o paso secundario no fatal, pero el archivo descargado es íntegro y válido.");
            }

            retCode = outcome.EffectiveExitCode;
            finalFilepath = outcome.ResolvedFilePath;
        }

        if (retCode != 0 && nonRetryableFound)
            throw new NonRetryableDownloadError(lastErrorLine ?? "Error no reintentable en yt-dlp");

        if (retCode == 0 && !string.IsNullOrEmpty(finalFilepath) && File.Exists(finalFilepath) && new FileInfo(finalFilepath).Length > 0)
        {
            if (trimSilence)
            {
                loggerCallback?.Invoke($"[SISTEMA] Recortando silencios de: {Path.GetFileName(finalFilepath)}");
                var trimmed = TrimSilenceFfmpeg(finalFilepath, ffmpegLocation, cancelEvent, bitrate);
                if (trimmed && loggerCallback != null)
                    loggerCallback?.Invoke("[SISTEMA] Silencios recortados correctamente.");
            }

            if (embedLyrics && lyricsApiFallback)
            {
                var lrcPath = Path.ChangeExtension(finalFilepath, ".lrc");
                if (!File.Exists(lrcPath))
                {
                    loggerCallback?.Invoke($"[SISTEMA] Buscando letras de respaldo en LRCLIB para: {Path.GetFileName(finalFilepath)}");
                    var (titleEx, artistEx) = MetadataHelpers.ExtractTitleArtist(finalFilepath);
                    var ct = cancelEvent ?? CancellationToken.None;
                    var written = MetadataService.TryWriteLyricsAsync(finalFilepath, titleEx, artistEx, cancellationToken: ct).GetAwaiter().GetResult();
                    if (written && loggerCallback != null)
                        loggerCallback?.Invoke("[SISTEMA] Letras de respaldo sincronizadas guardadas en archivo .lrc.");
                }
            }
        }

        resolvedFilePath = finalFilepath;
        return retCode;
    }

    public static int SearchAndDownload(string query, string outputTemplate, string formatType = "mp3", string bitrate = "320k",
        bool sponsorblock = false, string? cookiesBrowser = null, string? playlistItems = null,
        string? rawArgs = null, Action<string>? loggerCallback = null,
        Action<Dictionary<string, string>>? progressCallback = null,
        string? ffmpegLocation = null, string? proxy = null, bool normalize = false,
        bool embedLyrics = false, CancellationToken? cancelEvent = null,
        bool trimSilence = false, bool lyricsApiFallback = true, string? cookiesPath = null,
        string searchSource = "YouTube Music")
    {
        return SearchAndDownloadCore(query, outputTemplate, formatType, bitrate, sponsorblock, cookiesBrowser,
            playlistItems, rawArgs, loggerCallback, progressCallback, ffmpegLocation, proxy,
            normalize, embedLyrics, cancelEvent, trimSilence, lyricsApiFallback, cookiesPath, searchSource, out _, out _);
    }

    private static int SearchAndDownloadCore(string query, string outputTemplate, string formatType, string bitrate,
        bool sponsorblock, string? cookiesBrowser, string? playlistItems,
        string? rawArgs, Action<string>? loggerCallback,
        Action<Dictionary<string, string>>? progressCallback,
        string? ffmpegLocation, string? proxy, bool normalize,
        bool embedLyrics, CancellationToken? cancelEvent,
        bool trimSilence, bool lyricsApiFallback, string? cookiesPath,
        string searchSource, out string resolvedFilePath, out string capturedStderr)
    {
        resolvedFilePath = string.Empty;
        capturedStderr = string.Empty;
        CheckCancelled(cancelEvent);

        loggerCallback?.Invoke(Helpers.SanitizeLogMessage($"[SISTEMA] Buscando en {searchSource} para: {query}"));

        var searchLimit = query.Contains(" - Topic") ? 1 : 5;
        var metadata = MetadataService.GetMetadata(query, isSearch: true, limit: searchLimit,
            cookiesBrowser: cookiesBrowser, proxy: proxy,
            loggerCallback: loggerCallback, cookiesPath: cookiesPath, searchSource: searchSource);

        if (metadata == null || metadata.Entries.Count == 0)
        {
            loggerCallback?.Invoke("[ERROR] No se encontraron resultados.");
            throw new NoResultsFound("No se encontraron resultados para la búsqueda.");
        }

        var scoredEntries = metadata.Entries.Select(e => (MetadataHelpers.Score(e), e)).ToList();
        if (searchSource == "YouTube Music")
        {
            scoredEntries.Sort((a, b) => b.Item1.CompareTo(a.Item1));
        }
        var bestEntry = scoredEntries[0].Item2;

        loggerCallback?.Invoke(Helpers.SanitizeLogMessage($"[SISTEMA] Seleccionado: {bestEntry.Title}"));

        return DownloadUrlCore(bestEntry.Url ?? "", outputTemplate, formatType, bitrate,
            sponsorblock, cookiesBrowser, playlistItems, rawArgs,
            loggerCallback, progressCallback, ffmpegLocation, proxy,
            normalize, embedLyrics, cancelEvent, trimSilence, lyricsApiFallback,
            cookiesPath: cookiesPath, out resolvedFilePath, out capturedStderr);
    }

    public static bool DownloadWithRetry(DownloadOperation downloadFunc,
        CancellationToken? cancelEvent = null,
        Action<string>? loggerCallback = null,
        Action<Dictionary<string, string>>? progressCallback = null)
    {
        for (var attempt = 1; attempt <= Constants.MaxRetries; attempt++)
        {
            try
            {
                CheckCancelled(cancelEvent);
                var result = downloadFunc(cancelEvent, loggerCallback, progressCallback);
                if (result != 0)
                    throw new RuntimeError($"yt-dlp.exe retornó código {result}");
                return true;
            }
            catch (OperationCanceledException) { throw; }
            catch (NonRetryableDownloadError e)
            {
                loggerCallback?.Invoke($"[ERROR] Error crítico no reintentable: {e.Message}");
                return false;
            }
            catch (FileNotFoundException e)
            {
                loggerCallback?.Invoke($"[ERROR] Error crítico no reintentable: {e.Message}");
                return false;
            }
            catch (UnauthorizedAccessException e)
            {
                loggerCallback?.Invoke($"[ERROR] Error crítico no reintentable: {e.Message}");
                return false;
            }
            catch (NoResultsFound e)
            {
                loggerCallback?.Invoke($"[ERROR] {e.Message}");
                return false;
            }
            catch (Exception e)
            {
                var errLower = e.Message.ToLowerInvariant();
                if (NonRetryablePatterns.Any(p => errLower.Contains(p)))
                {
                    loggerCallback?.Invoke($"[ERROR] Error crítico no reintentable: {e.Message}");
                    return false;
                }

                if (errLower.Contains("cookies") || errLower.Contains("dpapi"))
                {
                    loggerCallback?.Invoke($"[ERROR] Error al cargar cookies: {e.Message}");
                }

                if (attempt < Constants.MaxRetries)
                {
                    var waitTime = (int)Math.Pow(Constants.RetryBackoffBase, attempt);
                    loggerCallback?.Invoke($"[AVISO] Intento {attempt}/{Constants.MaxRetries} fallido: {e.Message}");
                    loggerCallback?.Invoke($"[SISTEMA] Reintentando en {waitTime}s...");
                    if (cancelEvent.HasValue)
                    {
                        if (cancelEvent.Value.WaitHandle.WaitOne(waitTime * 1000))
                        {
                            CheckCancelled(cancelEvent);
                        }
                    }
                    else
                    {
                        Thread.Sleep(waitTime * 1000);
                    }
                }
                else
                {
                    loggerCallback?.Invoke($"[ERROR] Fallo tras {Constants.MaxRetries} intentos: {e.Message}");
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Descarga una pista o consulta con reintentos y verificación.
    /// No llamar desde el hilo de UI; usar <c>Task.Run</c> porque ejecuta llamadas bloqueantes sobre subprocesos.
    /// </summary>
    public static Models.DownloadResult DownloadItem(
        string queryOrUrl,
        string formatType = "mp3",
        string bitrate = "320k",
        string? outFolder = null,
        bool isSearch = false,
        bool sponsorblock = false,
        string? cookiesBrowser = null,
        string? playlistItems = null,
        string? rawArgs = null,
        Action<string>? loggerCallback = null,
        Action<Dictionary<string, string>>? progressCallback = null,
        string? ffmpegLocation = null,
        string? proxy = null,
        bool normalize = false,
        bool embedLyrics = false,
        CancellationToken? cancelEvent = null,
        bool trimSilence = false,
        bool lyricsApiFallback = true,
        string? cookiesPath = null,
        bool isEnumerate = false,
        int itemIndex = 0,
        string searchSource = "YouTube Music")
    {
        var targetFolder = outFolder ?? AppConfig.GetDefaultDownloadsFolder();
        Directory.CreateDirectory(targetFolder);

        string filenamePattern;
        if (isEnumerate)
        {
            filenamePattern = itemIndex > 0 ? $"{itemIndex:D2} - %(title)s.%(ext)s" : "%(autonumber)02d - %(title)s.%(ext)s";
        }
        else
        {
            filenamePattern = "%(title)s.%(ext)s";
        }

        var outputTemplate = Path.Combine(targetFolder, filenamePattern);

        try
        {
            var resolvedPath = string.Empty;
            var exitCode = -1;
            string? lastFailureReason = null;
            string? lastStderr = null;

            var ok = DownloadWithRetry((ct, log, prog) =>
            {
                string attemptStderr = string.Empty;
                try
                {
                    if (isSearch || !Helpers.IsUrl(queryOrUrl))
                    {
                        exitCode = SearchAndDownloadCore(queryOrUrl, outputTemplate, formatType, bitrate,
                            sponsorblock, cookiesBrowser, playlistItems, rawArgs, log,
                            prog, ffmpegLocation, proxy, normalize, embedLyrics, ct,
                            trimSilence, lyricsApiFallback, cookiesPath, searchSource, out resolvedPath, out attemptStderr);
                    }
                    else
                    {
                        exitCode = DownloadUrlCore(queryOrUrl, outputTemplate, formatType, bitrate,
                            sponsorblock, cookiesBrowser, playlistItems, rawArgs, log,
                            prog, ffmpegLocation, proxy, normalize, embedLyrics, ct,
                            trimSilence, lyricsApiFallback, cookiesPath, out resolvedPath, out attemptStderr);
                    }

                    return exitCode;
                }
                catch (Exception ex)
                {
                    lastFailureReason = ex.Message;
                    if (string.IsNullOrWhiteSpace(lastStderr) && !string.IsNullOrWhiteSpace(ex.Message))
                    {
                        lastStderr = ex.Message;
                    }
                    throw;
                }
                finally
                {
                    if (!string.IsNullOrWhiteSpace(attemptStderr))
                    {
                        lastStderr = attemptStderr;
                    }
                }
            }, cancelEvent, loggerCallback, progressCallback);

            var hasVerifiedFile = !string.IsNullOrWhiteSpace(resolvedPath) && File.Exists(resolvedPath);
            var succeeded = ok && exitCode == 0 && hasVerifiedFile;
            var finalPath = hasVerifiedFile ? resolvedPath! : targetFolder;

            if (succeeded)
            {
                return new Models.DownloadResult
                {
                    Success = true,
                    TargetFolder = targetFolder,
                    FilePath = finalPath,
                    ExitCode = 0
                };
            }

            if (ok && exitCode == 0 && !hasVerifiedFile && string.IsNullOrWhiteSpace(lastStderr) && string.IsNullOrWhiteSpace(lastFailureReason))
            {
                return new Models.DownloadResult
                {
                    Success = false,
                    TargetFolder = targetFolder,
                    FilePath = finalPath,
                    ExitCode = exitCode,
                    ErrorMessage = "Archivo no encontrado tras la descarga."
                };
            }

            var diagnosticSource = !string.IsNullOrWhiteSpace(lastStderr) ? lastStderr : lastFailureReason;
            var classified = DownloadErrorClassifier.Classify(diagnosticSource, exitCode);
            loggerCallback?.Invoke(Helpers.SanitizeLogMessage($"[ERROR] Diagnóstico: {classified.Category} | {classified.TechnicalDetail}"));

            return new Models.DownloadResult
            {
                Success = false,
                TargetFolder = targetFolder,
                FilePath = finalPath,
                ExitCode = exitCode,
                ErrorCategory = classified.Category,
                ErrorMessage = classified.FriendlyMessage,
                TechnicalDetail = classified.TechnicalDetail
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var classified = DownloadErrorClassifier.Classify(ex.Message, -1);
            return new Models.DownloadResult
            {
                Success = false,
                TargetFolder = targetFolder,
                ExitCode = -1,
                ErrorCategory = classified.Category,
                ErrorMessage = classified.FriendlyMessage,
                TechnicalDetail = classified.TechnicalDetail
            };
        }
    }
}

public class DownloadCancelled : OperationCanceledException
{
    public DownloadCancelled(string message) : base(message) { }
}

public class NoResultsFound : Exception
{
    public NoResultsFound(string message) : base(message) { }
}

public class NonRetryableDownloadError : Exception
{
    public NonRetryableDownloadError(string message) : base(message) { }
}

public class RuntimeError : Exception
{
    public RuntimeError(string message) : base(message) { }
}