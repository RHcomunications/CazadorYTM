namespace CazadorYTM.Core.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

public static class BinaryManager
{
    private static readonly ReaderWriterLockSlim _cacheLock = new();

    private static Lazy<string?> _ffmpegPathLazy = null!;
    private static Lazy<string?> _ffprobePathLazy = null!;
    private static Lazy<string?> _denoPathLazy = null!;
    private static Lazy<string?> _ytDlpPathLazy = null!;
    private static Lazy<string?> _cookiesPathLazy = null!;

    private static readonly bool IsWindows = Environment.OSVersion.Platform == PlatformID.Win32NT;

    static BinaryManager()
    {
        ResetLazyCaches();
    }

    private static void ResetLazyCaches()
    {
        _ffmpegPathLazy = new Lazy<string?>(() => FindFfmpegPathImpl(null), LazyThreadSafetyMode.PublicationOnly);
        _ffprobePathLazy = new Lazy<string?>(() => FindFfprobePathImpl(null), LazyThreadSafetyMode.PublicationOnly);
        _denoPathLazy = new Lazy<string?>(() => GetDenoPathImpl(null), LazyThreadSafetyMode.PublicationOnly);
        _ytDlpPathLazy = new Lazy<string?>(() => GetYtDlpPathImpl("."), LazyThreadSafetyMode.PublicationOnly);
        _cookiesPathLazy = new Lazy<string?>(() => ResolveCookiesPathImpl(null), LazyThreadSafetyMode.PublicationOnly);
    }

    public static void ClearCache()
    {
        _cacheLock.EnterWriteLock();
        try { ResetLazyCaches(); }
        finally { _cacheLock.ExitWriteLock(); }
    }

    public static string? FindFfmpegPath(string? extraDir = null)
    {
        if (!string.IsNullOrEmpty(extraDir))
            return FindFfmpegPathImpl(extraDir);

        _cacheLock.EnterReadLock();
        try { return _ffmpegPathLazy.Value; }
        finally { _cacheLock.ExitReadLock(); }
    }

    private static string? FindFfmpegPathImpl(string? extraDir)
    {
        var searchDirs = new List<string>();
        var baseDir = Helpers.GetBaseDir();
        searchDirs.Add(baseDir);
        var internalPath = Path.Combine(baseDir, "internal");
        if (Directory.Exists(internalPath))
            searchDirs.Add(internalPath);

        if (!string.IsNullOrEmpty(extraDir))
            searchDirs.Insert(0, extraDir);

        foreach (var d in searchDirs)
        {
            var ffmpegPath = Path.Combine(d, IsWindows ? "ffmpeg.exe" : "ffmpeg");
            var ffprobePath = Path.Combine(d, IsWindows ? "ffprobe.exe" : "ffprobe");
            if (File.Exists(ffmpegPath) && File.Exists(ffprobePath))
                return d;
        }

        var ffmpegSys = FindInPath("ffmpeg");
        var ffprobeSys = FindInPath("ffprobe");
        if (ffmpegSys != null && ffprobeSys != null)
            return Path.GetDirectoryName(ffmpegSys);

        return null;
    }

    public static string? FindFfprobePath(string? extraDir = null)
    {
        if (!string.IsNullOrEmpty(extraDir))
            return FindFfprobePathImpl(extraDir);

        _cacheLock.EnterReadLock();
        try { return _ffprobePathLazy.Value; }
        finally { _cacheLock.ExitReadLock(); }
    }

    private static string? FindFfprobePathImpl(string? extraDir)
    {
        var dirPath = FindFfmpegPath(extraDir);
        if (dirPath != null)
        {
            var exe = Path.Combine(dirPath, IsWindows ? "ffprobe.exe" : "ffprobe");
            if (File.Exists(exe))
                return exe;
        }

        var sysPath = FindInPath("ffprobe");
        return sysPath;
    }

    public static string? GetFfplayPath(string? extraDir = null)
    {
        var dirPath = FindFfmpegPath(extraDir);
        if (dirPath != null)
        {
            var exe = Path.Combine(dirPath, IsWindows ? "ffplay.exe" : "ffplay");
            if (File.Exists(exe))
                return exe;
        }

        return FindInPath("ffplay");
    }

    public static bool CheckFfmpeg() => FindFfmpegPath() != null;

    public static string? GetDenoPath(string? baseDir = null)
    {
        if (!string.IsNullOrEmpty(baseDir) && baseDir != ".")
            return GetDenoPathImpl(baseDir);

        _cacheLock.EnterReadLock();
        try { return _denoPathLazy.Value; }
        finally { _cacheLock.ExitReadLock(); }
    }

    private static string? GetDenoPathImpl(string? baseDir) =>
        FindExecutable("deno", baseDir, throwIfMissing: false);

    public static string? GetYtDlpPath(string? baseDir = null)
    {
        if (!string.IsNullOrEmpty(baseDir) && baseDir != ".")
            return GetYtDlpPathImpl(baseDir);

        _cacheLock.EnterReadLock();
        try { return _ytDlpPathLazy.Value; }
        finally { _cacheLock.ExitReadLock(); }
    }

    private static string? GetYtDlpPathImpl(string? baseDir) =>
        FindExecutable("yt-dlp", baseDir, throwIfMissing: true);

    private static string? FindExecutable(string baseName, string? baseDir, bool throwIfMissing)
    {
        var resolvedBase = string.IsNullOrEmpty(baseDir) || baseDir == "." ? Helpers.GetBaseDir() : baseDir;
        var searchDirs = new List<string>
        {
            resolvedBase,
            Path.Combine(resolvedBase, "internal")
        };

        var trimmedBase = Path.TrimEndingDirectorySeparator(resolvedBase);
        if (IsWindows && Path.GetFileName(trimmedBase).Equals("internal", StringComparison.OrdinalIgnoreCase))
        {
            searchDirs.Add(Path.GetDirectoryName(trimmedBase) ?? string.Empty);
        }

        var exeName = IsWindows ? $"{baseName}.exe" : baseName;
        foreach (var d in searchDirs)
        {
            if (string.IsNullOrEmpty(d)) continue;
            var p = Path.Combine(d, exeName);
            if (File.Exists(p))
                return p;
        }

        var sysPath = FindInPath(baseName);
        if (sysPath != null || !throwIfMissing)
            return sysPath;

        throw new FileNotFoundException($"¡Ejecutable '{exeName}' no encontrado! Abre Preferencias > Herramientas > Comprobar y Actualizar Componentes.");
    }

    public static string? ResolveCookiesPath(string? providedPath = null)
    {
        if (!string.IsNullOrEmpty(providedPath))
        {
            return ResolveCookiesPathImpl(providedPath);
        }

        _cacheLock.EnterReadLock();
        try { return _cookiesPathLazy.Value; }
        finally { _cacheLock.ExitReadLock(); }
    }

    private static string? ResolveCookiesPathImpl(string? providedPath)
    {
        if (!string.IsNullOrEmpty(providedPath) && File.Exists(providedPath))
            return providedPath;

        try
        {
            var appDataCookies = Helpers.GetDefaultCookiesPath();
            if (File.Exists(appDataCookies))
                return appDataCookies;
        }
        catch { }

        try
        {
            var localCookies = Path.Combine(Helpers.GetBaseDir(), "cookies.txt");
            if (File.Exists(localCookies))
                return localCookies;
        }
        catch { }

        return null;
    }

    private static string? FindInPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv))
            return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator))
        {
            try
            {
                var fullPath = Path.Combine(dir, fileName);
                if (File.Exists(fullPath))
                    return fullPath;

                if (IsWindows && !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    var exePath = fullPath + ".exe";
                    if (File.Exists(exePath))
                        return exePath;
                }
            }
            catch { }
        }

        return null;
    }

    public static int CleanOldBinaryBackups(string? baseDir = null)
    {
        var resolvedBase = string.IsNullOrEmpty(baseDir) ? Helpers.GetBaseDir() : baseDir;
        var dirsToClean = new List<string> { resolvedBase };
        var internalDir = Path.Combine(resolvedBase, "internal");
        if (Directory.Exists(internalDir))
            dirsToClean.Add(internalDir);

        var cleanedCount = 0;
        foreach (var dir in dirsToClean)
        {
            if (!Directory.Exists(dir)) continue;

            try
            {
                var files = Directory.GetFiles(dir, "*.*", SearchOption.TopDirectoryOnly)
                    .Where(f => f.EndsWith(".old", StringComparison.OrdinalIgnoreCase) ||
                                f.EndsWith(".download", StringComparison.OrdinalIgnoreCase));

                foreach (var file in files)
                {
                    try
                    {
                        File.Delete(file);
                        cleanedCount++;
                    }
                    catch
                    {
                        // File might be locked or in use, ignore silently
                    }
                }
            }
            catch
            {
                // Access issues, ignore
            }
        }

        return cleanedCount;
    }
}