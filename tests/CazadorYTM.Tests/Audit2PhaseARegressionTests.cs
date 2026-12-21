namespace CazadorYTM.Tests;

using System;
using System.IO;
using CazadorYTM.Core.Services;
using Xunit;

public class Audit2PhaseARegressionTests
{
    [Fact]
    public void BinaryManager_ResolveCookiesPath_HonorsExplicitProvidedPath()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_bm_cookies_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var customCookies = Path.Combine(tempDir, "custom_cookies.txt");
            File.WriteAllText(customCookies, "# Netscape HTTP Cookie File\n");

            var resolved = BinaryManager.ResolveCookiesPath(customCookies);
            Assert.Equal(customCookies, resolved);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void DownloadEngine_CleanupTempFiles_MatchesOnlyNumericFormatSuffixes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_clean_tmp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Should be deleted: prefix "Track.f mix" matches after stripping ".f140" and ".part"
            var matchingPart = Path.Combine(tempDir, "Track.f mix.f140.mp4.part");
            // Should NOT be deleted: different prefix
            var unrelatedPart = Path.Combine(tempDir, "OtherSong.f140.mp4.part");

            File.WriteAllText(matchingPart, "partial");
            File.WriteAllText(unrelatedPart, "other");

            DownloadEngine.CleanupTempFiles(tempDir, prefix: "Track.f mix");

            Assert.False(File.Exists(matchingPart));
            Assert.True(File.Exists(unrelatedPart));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void DownloadEngine_CleanupTempFiles_ConcurrentDownloads_PreservesActiveSiblingPart()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_clean_conc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var failedPart = Path.Combine(tempDir, "FailedTrack.webm.part");
            var failedVtt = Path.Combine(tempDir, "FailedTrack.es.vtt");
            var failedMeta = Path.Combine(tempDir, "FailedTrack.meta");
            var activeSiblingPart = Path.Combine(tempDir, "ActiveTrack.m4a.part");

            File.WriteAllText(failedPart, "failed");
            File.WriteAllText(failedVtt, "WEBVTT");
            File.WriteAllText(failedMeta, "meta");
            File.WriteAllText(activeSiblingPart, "still-downloading");

            DownloadEngine.CleanupTempFiles(tempDir, prefix: "FailedTrack");

            Assert.False(File.Exists(failedPart));
            Assert.False(File.Exists(failedVtt));
            Assert.False(File.Exists(failedMeta));
            Assert.True(File.Exists(activeSiblingPart));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void DownloadEngine_CleanupTempFiles_MatchesCleanedTitleAndEnforcesWordBoundary()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_clean_boundary_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Cleaned suffix candidate: yt-dlp removes " (Official Video)"
            var cleanedPart = Path.Combine(tempDir, "Cancion.webm.part");
            File.WriteAllText(cleanedPart, "partial");

            // 2. Word boundary: prefix "Song" must delete "Song.m4a.part" but keep "Songbird.m4a.part"
            var exactSongPart = Path.Combine(tempDir, "Song.m4a.part");
            var songbirdPart = Path.Combine(tempDir, "Songbird.m4a.part");
            File.WriteAllText(exactSongPart, "exact");
            File.WriteAllText(songbirdPart, "sibling");

            DownloadEngine.CleanupTempFiles(tempDir, new[] { "Cancion (Official Video)", "Cancion", "Song" });

            Assert.False(File.Exists(cleanedPart));
            Assert.False(File.Exists(exactSongPart));
            Assert.True(File.Exists(songbirdPart));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
