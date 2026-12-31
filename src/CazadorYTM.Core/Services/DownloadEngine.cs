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

    private sealed class DownloadAttemptDiagnostics
    {
        public string CommandLine { get; set; } = string.Empty;
        public string CapturedStdout { get; set; } = string.Empty;
        public string CapturedStderr { get; set; } = string.Empty;
        public string ExtractedFilePath { get; set; } = string.Empty;
        public List<string> CandidatePaths { get; } = new();
        public List<string> DiskChecks { get; } = new();
        public bool TimedOut { get; set; }
        public bool Canceled { get; set; }
        public TimeSpan Duration { get; set; }
        public int ExitCode { get; set; } = -1;
        public bool RecoveredFromNonFatalExit { get; set; }
    }

    internal static bool IsActivePartFile(string partPath, DateTime? downloadStartedUtc)
    {
        if (string.IsNullOrWhiteSpace(partPath) || !File.Exists(partPath))
        {
            return false;
        }

        if (!downloadStartedUtc.HasValue)
        {
            return true;
        }

        try
        {
            var lastWriteUtc = File.GetLastWriteTimeUtc(partPath);
            // A .part file written during (or within 2s of) this attempt is active; older ones are stale orphans.
            return lastWriteUtc >= downloadStartedUtc.Value.AddSeconds(-2);
        }
        catch
        {
            return false;
        }
    }

    internal static List<string> FindCandidateFilesInFolder(
        string? folder,
        string? formatType,
        DateTime startedUtc,
        IReadOnlyDictionary<string, DateTime>? preExistingSnapshot = null)
    {
        var matches = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return matches;
        }

        var expectedExt = string.IsNullOrWhiteSpace(formatType)
            ? null
            : "." + formatType.Trim().TrimStart('.').ToLowerInvariant();
        var allowedExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".flac", ".m4a", ".opus", ".wav", ".ogg", ".wma", ".aac", ".webm", ".mp4"
        };

        try
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var ext = Path.GetExtension(file);
                if (ext.Equals(".part", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".ytdl", StringComparison.OrdinalIgnoreCase) ||
                    !allowedExts.Contains(ext))
                {
                    continue;
                }

                if (expectedExt != null && !ext.Equals(expectedExt, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                DateTime lastWriteUtc;
                long length;
                try
                {
                    var fi = new FileInfo(file);
                    lastWriteUtc = fi.LastWriteTimeUtc;
                    length = fi.Length;
                }
                catch
                {
                    continue;
                }

                if (length <= 0)
                {
                    continue;
                }

                var isNewOrUpdated = false;
                if (preExistingSnapshot != null)
                {
                    if (!preExistingSnapshot.TryGetValue(file, out var prevWriteUtc) || lastWriteUtc > prevWriteUtc)
                    {
                        isNewOrUpdated = true;
                    }
                }
                else if (lastWriteUtc >= startedUtc.AddSeconds(-2))
                {
                    isNewOrUpdated = true;
                }

                if (isNewOrUpdated)
                {
                    matches.Add(file);
                }
            }
        }
        catch
        {
        }

        return matches
            .OrderByDescending(p =>
            {
                try { return File.GetLastWriteTimeUtc(p); }
                catch { return DateTime.MinValue; }
            })
            .ToList();
    }

    internal static Dictionary<string, DateTime> SnapshotFolder(string? folder)
    {
        var snapshot = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return snapshot;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                try
                {
                    snapshot[file] = File.GetLastWriteTimeUtc(file);
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        return snapshot;
    }

    public static (int EffectiveExitCode, string ResolvedFilePath, bool RecoveredFromNonFatalExit) ResolveDownloadOutcome(
        int exitCode,
        string? finalFilepath,
        string outputTemplate,
        string? formatType,
        bool nonRetryableFound,
        Func<string, bool>? mediaIntegrityValidator = null,
        DateTime? downloadStartedUtc = null,
        IEnumerable<string>? extraCandidatePaths = null,
        IList<string>? diskChecks = null)
    {
        var candidates = new List<string>();
        void AddCandidate(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var trimmed = path.Trim();
            if (!candidates.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(trimmed);
            }
        }

        AddCandidate(finalFilepath);
        if (!string.IsNullOrWhiteSpace(finalFilepath) && !string.IsNullOrWhiteSpace(formatType))
        {
            AddCandidate(Path.ChangeExtension(finalFilepath.Trim(), "." + formatType.ToLowerInvariant()));
        }
        if (extraCandidatePaths != null)
        {
            foreach (var extra in extraCandidatePaths)
            {
                AddCandidate(extra);
            }
        }
        AddCandidate(outputTemplate);

        bool IsUsableOutputFile(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                diskChecks?.Add("candidate=(empty) -> invalid");
                return false;
            }
            if (path.Contains("%(", StringComparison.Ordinal))
            {
                diskChecks?.Add($"{Path.GetFileName(path)} -> template-placeholder (skipped)");
                return false;
            }
            var ext = Path.GetExtension(path);
            if (ext.Equals(".part", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".ytdl", StringComparison.OrdinalIgnoreCase))
            {
                diskChecks?.Add($"{Path.GetFileName(path)} -> temp-extension (skipped)");
                return false;
            }
            if (!File.Exists(path))
            {
                diskChecks?.Add($"{Path.GetFileName(path)} -> missing");
                return false;
            }
            if (IsActivePartFile(path + ".part", downloadStartedUtc))
            {
                diskChecks?.Add($"{Path.GetFileName(path)} -> active .part sibling present (rejected)");
                return false;
            }
            try
            {
                var length = new FileInfo(path).Length;
                if (length <= 0)
                {
                    diskChecks?.Add($"{Path.GetFileName(path)} -> 0 bytes (rejected)");
                    return false;
                }
                var stalePartNote = File.Exists(path + ".part") ? " [stale .part ignored]" : string.Empty;
                diskChecks?.Add($"{Path.GetFileName(path)} -> exists, {length} bytes{stalePartNote}");
                return true;
            }
            catch (Exception ex)
            {
                diskChecks?.Add($"{Path.GetFileName(path)} -> stat error: {ex.Message}");
                return false;
            }
        }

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

        foreach (var candidate in candidates)
        {
            if (!IsUsableOutputFile(candidate))
            {
                continue;
            }

            if (exitCode == 0)
            {
                return (0, candidate, false);
            }

            // H1/H4: Validate the real artifact on disk regardless of nonRetryableFound or exit code/timeout.
            if (validator(candidate))
            {
                diskChecks?.Add($"{Path.GetFileName(candidate)} -> media validation OK (recovered from exit {exitCode}{(nonRetryableFound ? ", nonRetryableFlag=true" : string.Empty)})");
                return (0, candidate, true);
            }

            diskChecks?.Add($"{Path.GetFileName(candidate)} -> media validation FAILED");
        }

        return exitCode == 0
            ? (1, string.Empty, false)
            : (exitCode, string.Empty, false);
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
            normalize, embedLyrics, cancelEvent, trimSilence, lyricsApiFallback, cookiesPath,
            diagnosticVerbose: false, out _, out _, out _);
    }

    private static int DownloadUrlCore(string url, string outputTemplate, string formatType, string bitrate,
        bool sponsorblock, string? cookiesBrowser, string? playlistItems,
        string? rawArgs, Action<string>? loggerCallback,
        Action<Dictionary<string, string>>? progressCallback,
        string? ffmpegLocation, string? proxy, bool normalize,
        bool embedLyrics, CancellationToken? cancelEvent,
        bool trimSilence, bool lyricsApiFallback, string? cookiesPath,
        bool diagnosticVerbose,
        out string resolvedFilePath, out string capturedStderr, out DownloadAttemptDiagnostics diagnostics)
    {
        resolvedFilePath = string.Empty;
        capturedStderr = string.Empty;
        diagnostics = new DownloadAttemptDiagnostics();
        CheckCancelled(cancelEvent);

        var exe = BinaryManager.GetYtDlpPath();
        if (string.IsNullOrEmpty(exe))
        {
            throw new InvalidOperationException("No se encontró yt-dlp.");
        }

        var targetFolder = Path.GetDirectoryName(outputTemplate);
        var preSnapshot = SnapshotFolder(targetFolder);
        var downloadStartedUtc = DateTime.UtcNow;
        var sw = Stopwatch.StartNew();
        var printTmpPath = Path.Combine(Path.GetTempPath(), $"cazador_print_{Guid.NewGuid():N}.txt");

        var args = YtDlpArgumentBuilder.Build(formatType, bitrate, sponsorblock, cookiesBrowser,
            playlistItems, rawArgs, ffmpegLocation, proxy, normalize, embedLyrics,
            cookiesPath: cookiesPath, diagnosticVerbose: diagnosticVerbose, printFilePath: printTmpPath);

        args.Add("-o");
        args.Add(outputTemplate);
        args.Add("--no-playlist");
        args.Add("--");
        args.Add(url);

        diagnostics.CommandLine = $"{Path.GetFileName(exe)} {YtDlpArgumentBuilder.FormatArgsForLog(args)}";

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

        ProcessResult runResult;
        try
        {
            runResult = ProcessRunner.RunAsync(
                exe,
                args,
                timeoutMs: DownloadTimeoutMs,
                cancellationToken: cancelEvent ?? CancellationToken.None,
                outputLineCallback: line => ProcessLineCore(line, isStderr: false),
                errorLineCallback: line => ProcessLineCore(line, isStderr: true)).GetAwaiter().GetResult();
        }
        finally
        {
            sw.Stop();
        }

        var extraCandidates = new List<string>();
        try
        {
            if (File.Exists(printTmpPath))
            {
                foreach (var printed in File.ReadAllLines(printTmpPath, Encoding.UTF8))
                {
                    var trimmed = printed.Trim();
                    if (!string.IsNullOrWhiteSpace(trimmed))
                    {
                        extraCandidates.Add(trimmed);
                        finalFilepath = trimmed;
                    }
                }
            }
        }
        catch { }
        finally
        {
            try { if (File.Exists(printTmpPath)) File.Delete(printTmpPath); } catch { }
        }

        var snapshotCandidates = FindCandidateFilesInFolder(targetFolder, formatType, downloadStartedUtc, preSnapshot);
        foreach (var sc in snapshotCandidates)
        {
            if (!extraCandidates.Contains(sc, StringComparer.OrdinalIgnoreCase))
            {
                extraCandidates.Add(sc);
            }
        }

        diagnostics.Duration = sw.Elapsed;
        diagnostics.TimedOut = runResult.TimedOut;
        diagnostics.Canceled = runResult.Canceled;
        diagnostics.ExitCode = runResult.ExitCode;
        diagnostics.CapturedStdout = runResult.StandardOutput;
        diagnostics.ExtractedFilePath = finalFilepath;
        diagnostics.CandidatePaths.AddRange(extraCandidates);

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
        diagnostics.CapturedStderr = capturedStderr;

        if (runResult.Canceled)
        {
            throw new DownloadCancelled("Descarga cancelada por el usuario.");
        }

        if (runResult.TimedOut)
        {
            loggerCallback?.Invoke("[AVISO] La descarga superó el tiempo máximo permitido y fue detenida. Verificando archivo en disco...");
        }

        if (progressCallback != null && !runResult.TimedOut)
        {
            progressCallback(new Dictionary<string, string> { { "status", "finished" } });
        }

        // H1/H2/H3/H4: Always verify the real artifact on disk, even on nonRetryableFound or TimedOut.
        var outcome = ResolveDownloadOutcome(
            runResult.ExitCode,
            finalFilepath,
            outputTemplate,
            formatType,
            nonRetryableFound,
            mediaIntegrityValidator: null,
            downloadStartedUtc: downloadStartedUtc,
            extraCandidatePaths: extraCandidates,
            diskChecks: diagnostics.DiskChecks);

        if (outcome.RecoveredFromNonFatalExit)
        {
            diagnostics.RecoveredFromNonFatalExit = true;
            loggerCallback?.Invoke($"[AVISO] yt-dlp finalizó con código {runResult.ExitCode}{(runResult.TimedOut ? " (timeout)" : string.Empty)} tras un aviso o paso secundario, pero el archivo descargado es íntegro y válido.");
        }

        var retCode = outcome.EffectiveExitCode;
        finalFilepath = outcome.ResolvedFilePath;

        if (retCode != 0)
        {
            loggerCallback?.Invoke(Helpers.SanitizeLogMessage(
                $"[DIAGNOSTICO] cmd=\"{diagnostics.CommandLine}\" exit={runResult.ExitCode} timedOut={runResult.TimedOut} ms={(long)sw.Elapsed.TotalMilliseconds} checks={string.Join("; ", diagnostics.DiskChecks)}"));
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
            normalize, embedLyrics, cancelEvent, trimSilence, lyricsApiFallback, cookiesPath, searchSource,
            diagnosticVerbose: false, out _, out _, out _);
    }

    private static int SearchAndDownloadCore(string query, string outputTemplate, string formatType, string bitrate,
        bool sponsorblock, string? cookiesBrowser, string? playlistItems,
        string? rawArgs, Action<string>? loggerCallback,
        Action<Dictionary<string, string>>? progressCallback,
        string? ffmpegLocation, string? proxy, bool normalize,
        bool embedLyrics, CancellationToken? cancelEvent,
        bool trimSilence, bool lyricsApiFallback, string? cookiesPath,
        string searchSource, bool diagnosticVerbose,
        out string resolvedFilePath, out string capturedStderr, out DownloadAttemptDiagnostics diagnostics)
    {
        resolvedFilePath = string.Empty;
        capturedStderr = string.Empty;
        diagnostics = new DownloadAttemptDiagnostics();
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
            cookiesPath: cookiesPath, diagnosticVerbose: diagnosticVerbose,
            out resolvedFilePath, out capturedStderr, out diagnostics);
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
        string searchSource = "YouTube Music",
        bool diagnosticVerbose = false)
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
            DownloadAttemptDiagnostics? lastDiagnostics = null;

            var ok = DownloadWithRetry((ct, log, prog) =>
            {
                string attemptStderr = string.Empty;
                DownloadAttemptDiagnostics? attemptDiag = null;
                try
                {
                    if (isSearch || !Helpers.IsUrl(queryOrUrl))
                    {
                        exitCode = SearchAndDownloadCore(queryOrUrl, outputTemplate, formatType, bitrate,
                            sponsorblock, cookiesBrowser, playlistItems, rawArgs, log,
                            prog, ffmpegLocation, proxy, normalize, embedLyrics, ct,
                            trimSilence, lyricsApiFallback, cookiesPath, searchSource, diagnosticVerbose,
                            out resolvedPath, out attemptStderr, out attemptDiag);
                    }
                    else
                    {
                        exitCode = DownloadUrlCore(queryOrUrl, outputTemplate, formatType, bitrate,
                            sponsorblock, cookiesBrowser, playlistItems, rawArgs, log,
                            prog, ffmpegLocation, proxy, normalize, embedLyrics, ct,
                            trimSilence, lyricsApiFallback, cookiesPath, diagnosticVerbose,
                            out resolvedPath, out attemptStderr, out attemptDiag);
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
                    if (attemptDiag != null)
                    {
                        lastDiagnostics = attemptDiag;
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
                    ExitCode = 0,
                    RecoveredFromNonFatalExit = lastDiagnostics?.RecoveredFromNonFatalExit ?? false,
                    TimedOut = lastDiagnostics?.TimedOut ?? false
                };
            }

            var diagnosticSource = !string.IsNullOrWhiteSpace(lastStderr) ? lastStderr : lastFailureReason;
            var classified = DownloadErrorClassifier.Classify(diagnosticSource, exitCode);
            var summaryLine = (ok && exitCode == 0 && !hasVerifiedFile)
                ? "El motor terminó con código 0 pero no se encontró un archivo válido en disco."
                : classified.FriendlyMessage;

            var reportContent = DiagnosticReportService.BuildDownloadDiagnosticReport(
                commandLine: lastDiagnostics?.CommandLine,
                exitCode: lastDiagnostics?.ExitCode ?? exitCode,
                timedOut: lastDiagnostics?.TimedOut ?? false,
                canceled: lastDiagnostics?.Canceled ?? false,
                duration: lastDiagnostics?.Duration ?? TimeSpan.Zero,
                capturedStdout: lastDiagnostics?.CapturedStdout,
                capturedStderr: diagnosticSource,
                extractedFilePath: lastDiagnostics?.ExtractedFilePath,
                candidatePaths: lastDiagnostics?.CandidatePaths,
                diskChecks: lastDiagnostics?.DiskChecks,
                summaryLine: summaryLine);
            var diagnosticFilePath = DiagnosticReportService.WriteDownloadDiagnosticFile(targetFolder, reportContent);

            loggerCallback?.Invoke(Helpers.SanitizeLogMessage($"[ERROR] Diagnóstico: {classified.Category} | {classified.TechnicalDetail}"));

            return new Models.DownloadResult
            {
                Success = false,
                TargetFolder = targetFolder,
                FilePath = finalPath,
                ExitCode = exitCode,
                ErrorCategory = classified.Category,
                ErrorMessage = summaryLine,
                TechnicalDetail = classified.TechnicalDetail,
                TimedOut = lastDiagnostics?.TimedOut ?? false,
                DiagnosticFilePath = diagnosticFilePath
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