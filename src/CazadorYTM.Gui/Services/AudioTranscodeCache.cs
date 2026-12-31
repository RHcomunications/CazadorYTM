namespace CazadorYTM.Gui.Services;

using System;
using System.Diagnostics;
using System.IO;
using CazadorYTM.Core.Services;

public class AudioTranscodeCache
{
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, string> _lruTranscodeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _lruOrder = new();
    private readonly HashSet<string> _pendingDeletes = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxLruCachedTracks = 5;

    private string? _currentTempWav;

    private void RetryPendingDeletesLocked()
    {
        if (_pendingDeletes.Count == 0) return;
        var toRemove = new List<string>();
        foreach (var path in _pendingDeletes)
        {
            if (path == _currentTempWav) continue;
            if (!File.Exists(path))
            {
                toRemove.Add(path);
                continue;
            }
            try
            {
                File.Delete(path);
                toRemove.Add(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        foreach (var p in toRemove) _pendingDeletes.Remove(p);
    }

    public async Task<string?> TryTranscodeToTempWavAsync(string sourcePath, System.Threading.CancellationToken cancellationToken = default)
    {
        string? tempWav = null;
        try
        {
            lock (_cacheLock)
            {
                if (_lruTranscodeCache.TryGetValue(sourcePath, out var cachedWav) && File.Exists(cachedWav))
                {
                    _lruOrder.Remove(sourcePath);
                    _lruOrder.AddFirst(sourcePath);
                    _currentTempWav = cachedWav;
                    return cachedWav;
                }
            }

            var ffmpegDir = BinaryManager.FindFfmpegPath();
            if (string.IsNullOrEmpty(ffmpegDir)) return null;

            var ffmpegExe = Path.Combine(ffmpegDir, Environment.OSVersion.Platform == PlatformID.Win32NT ? "ffmpeg.exe" : "ffmpeg");
            if (!File.Exists(ffmpegExe)) return null;

            var tempDir = Path.Combine(Path.GetTempPath(), "CazadorYTM_Player");
            Directory.CreateDirectory(tempDir);

            tempWav = Path.Combine(tempDir, $"cache_{Guid.NewGuid():N}.wav");

            var args = new[]
            {
                "-y", "-v", "error", "-i", sourcePath,
                "-vn", "-c:a", "pcm_s16le", tempWav
            };

            var runResult = await ProcessRunner.RunAsync(ffmpegExe, args, timeoutMs: 15000, cancellationToken: cancellationToken);

            // Accept a usable transcoded WAV (larger than the 44-byte RIFF header) even if ffmpeg exited non-zero on a warning.
            if (IsUsableTranscodedWav(tempWav, runResult.TimedOut, runResult.Canceled))
            {
                lock (_cacheLock)
                {
                    RetryPendingDeletesLocked();

                    // Evict oldest if exceeding capacity
                    while (_lruOrder.Count >= MaxLruCachedTracks)
                    {
                        var oldest = _lruOrder.Last?.Value;
                        if (oldest != null)
                        {
                            _lruOrder.RemoveLast();
                            if (_lruTranscodeCache.TryGetValue(oldest, out var oldestWav))
                            {
                                _lruTranscodeCache.Remove(oldest);
                                if (oldestWav != _currentTempWav && File.Exists(oldestWav))
                                {
                                    try { File.Delete(oldestWav); }
                                    catch { _pendingDeletes.Add(oldestWav); }
                                }
                                else if (oldestWav == _currentTempWav)
                                {
                                    _pendingDeletes.Add(oldestWav);
                                }
                            }
                        }
                        else break;
                    }

                    _lruTranscodeCache[sourcePath] = tempWav;
                    _lruOrder.AddFirst(sourcePath);
                    _currentTempWav = tempWav;
                }

                return tempWav;
            }

            try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch { }
        }
        catch (OperationCanceledException)
        {
            try { if (!string.IsNullOrEmpty(tempWav) && File.Exists(tempWav)) File.Delete(tempWav); } catch { }
            throw;
        }
        catch (Exception ex)
        {
            LogService.Instance.Error($"Fallo al decodificar audio con FFmpeg: {ex.Message}");
        }
        return null;
    }

    internal static bool IsUsableTranscodedWav(string? wavPath, bool timedOut, bool canceled)
    {
        if (timedOut || canceled || string.IsNullOrWhiteSpace(wavPath) || !File.Exists(wavPath))
        {
            return false;
        }

        try
        {
            return new FileInfo(wavPath).Length > 44;
        }
        catch
        {
            return false;
        }
    }

    public void CleanupAllTempCache()
    {
        lock (_cacheLock)
        {
            foreach (var wav in _lruTranscodeCache.Values)
            {
                try
                {
                    if (File.Exists(wav)) File.Delete(wav);
                }
                catch { }
            }
            _lruTranscodeCache.Clear();
            _lruOrder.Clear();
            _currentTempWav = null;
            RetryPendingDeletesLocked();
        }
    }

    public static void PurgeStaleTempFiles()
    {
        try
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "CazadorYTM_Player");
            if (!Directory.Exists(tempDir)) return;

            foreach (var wav in Directory.EnumerateFiles(tempDir, "cache_*.wav"))
            {
                try { File.Delete(wav); } catch { }
            }
        }
        catch { }
    }
}
