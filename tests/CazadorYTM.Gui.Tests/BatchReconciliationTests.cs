namespace CazadorYTM.Gui.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using CazadorYTM.Core.Models;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.ViewModels;
using Xunit;

public class BatchReconciliationTests
{
    [Fact]
    public void ReconcileBatchResults_CountsValidFileReportedAsFailed_AndLeavesRealFailureAsFailed()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_reconcile_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var startedUtc = DateTime.UtcNow.AddSeconds(-10);
            var okFile = Path.Combine(tempDir, "Track One.mp3");
            var falseNegFile = Path.Combine(tempDir, "Track Two.mp3");
            File.WriteAllBytes(okFile, new byte[2048]);
            File.WriteAllBytes(falseNegFile, new byte[2048]);

            var entry1 = new DownloadEntry { Title = "Track One" };
            var entry2 = new DownloadEntry { Title = "Track Two (Official Video)" };
            var entry3 = new DownloadEntry { Title = "Track Three" };

            var results = new List<(DownloadEntry Entry, DownloadResult Result)>
            {
                (entry1, new DownloadResult { Success = true, FilePath = okFile }),
                (entry2, new DownloadResult { Success = false, ErrorMessage = "Simulated exit 1" }),
                (entry3, new DownloadResult { Success = false, ErrorMessage = "Real failure" })
            };

            var (count, recovered) = DownloadViewModel.ReconcileBatchResults(tempDir, "mp3", results, startedUtc);

            Assert.Equal(2, count);
            Assert.Single(recovered);
            Assert.Same(entry2, recovered[0].Entry);
            Assert.Equal(falseNegFile, recovered[0].FilePath);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void CleanupTempFiles_WithPrefixSong_DoesNotDeleteSong2Part()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_prefix_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var targetPart = Path.Combine(tempDir, "Song.m4a.part");
            var siblingPart = Path.Combine(tempDir, "Song 2.m4a.part");
            File.WriteAllBytes(targetPart, new byte[64]);
            File.WriteAllBytes(siblingPart, new byte[64]);

            DownloadEngine.CleanupTempFiles(tempDir, new[] { "Song" });

            Assert.False(File.Exists(targetPart));
            Assert.True(File.Exists(siblingPart));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
