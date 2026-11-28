namespace CazadorYTM.Tests;

using System;
using System.IO;
using CazadorYTM.Core;
using Xunit;

public class Phase4RegressionTests
{
    [Fact]
    public void Helpers_FormatTemplate_ReplacesInSinglePassWithoutChainedSubstitution()
    {
        // A track title literally containing "{1}" must NOT be replaced by the second argument!
        var result = Helpers.FormatTemplate("Track: {0} | Error: {1}", "Song {1} Title", "Timeout");
        Assert.Equal("Track: Song {1} Title | Error: Timeout", result);
    }

    [Fact]
    public void HistoryManager_LoadFromDisk_BacksUpCorruptFileBeforeReturningEmpty()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_hist_bak_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var histPath = Path.Combine(tempDir, "history.json");
            File.WriteAllText(histPath, "{ corrupt json [[[");

            var mgr = new HistoryManager(histPath);
            var loaded = mgr.GetEntries();

            Assert.Empty(loaded);
            Assert.True(File.Exists(histPath + ".bak"));
            Assert.Contains("corrupt json", File.ReadAllText(histPath + ".bak"));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
