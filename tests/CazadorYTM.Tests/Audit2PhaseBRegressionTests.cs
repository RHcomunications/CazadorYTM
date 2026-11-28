namespace CazadorYTM.Tests;

using System;
using CazadorYTM.Core;
using CazadorYTM.Core.Models;
using Xunit;

public class Audit2PhaseBRegressionTests
{
    [Fact]
    public void DownloadHistoryRecord_RoundTripsUploaderDurationAndInvariantDate()
    {
        var original = new DownloadEntry
        {
            Title = "Bohemian Rhapsody",
            Url = "https://music.youtube.com/watch?v=fJ9rUzIMcZQ",
            Uploader = "Queen - Topic",
            Duration = 354,
            Format = "flac",
            Status = "OK",
            FilePath = @"C:\Music\Bohemian Rhapsody.flac",
            Timestamp = new DateTime(2026, 11, 28, 17, 30, 0)
        };

        var record = DownloadHistoryRecord.FromDownloadEntry(original);
        var json = JsonHelper.Serialize(record);
        var restored = JsonHelper.Deserialize<DownloadHistoryRecord>(json);

        Assert.NotNull(restored);
        var entry = restored!.ToDownloadEntry();
        Assert.Equal("Queen - Topic", entry.Uploader);
        Assert.Equal(354, entry.Duration);
        Assert.Equal(new DateTime(2026, 11, 28, 17, 30, 0), entry.Timestamp);
        Assert.Contains("Queen - Topic", entry.DisplayText);
        Assert.Contains("05:54", entry.DisplayText);
    }

    [Fact]
    public void DownloadHistoryRecord_DeserializesLegacyJsonWithoutUploaderOrDuration()
    {
        var legacyJson = "{\"title\":\"Old Track\",\"url\":\"https://youtu.be/abc12345678\",\"format\":\"mp3\",\"status\":\"OK\",\"file_path\":\"C:\\\\Music\\\\old.mp3\",\"date\":\"2026-01-15 10:00:00\"}";
        var record = JsonHelper.Deserialize<DownloadHistoryRecord>(legacyJson);

        Assert.NotNull(record);
        var entry = record!.ToDownloadEntry();
        Assert.Equal("Old Track", entry.Title);
        Assert.Null(entry.Uploader);
        Assert.Null(entry.Duration);
        Assert.Equal(new DateTime(2026, 1, 15, 10, 0, 0), entry.Timestamp);
    }
}
