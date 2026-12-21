namespace CazadorYTM.Tests;

using System.Linq;
using Xunit;
using CazadorYTM.Core;
using CazadorYTM.Core.Models;
using CazadorYTM.Core.Services;

public class DownloadEngineAndMetadataTests
{
    [Theory]
    [InlineData("--exec calc.exe")]
    [InlineData("--output=otro.mp3")]
    [InlineData("-o otro.mp3")]
    [InlineData("--proxy=http://evil")]
    [InlineData("--downloader-args=--x")]
    [InlineData("--exec-b calc.exe")]
    [InlineData("--netrc-c whoami")]
    [InlineData("--add-header Cookie:SID=1")]
    [InlineData("-j")]
    [InlineData("--parse-metadata title:foo")]
    [InlineData("--replace-in-metadata title a b")]
    [InlineData("--write-info-json")]
    [InlineData("--extractor-args youtube:player_client=web")]
    public void Build_RejectsDangerousRawArguments(string rawArgs)
        => Assert.Throws<ArgumentException>(() => YtDlpArgumentBuilder.Build(rawArgs: rawArgs));

    [Fact]
    public void Build_ConstructsValidArguments()
    {
        var args = YtDlpArgumentBuilder.Build(
            formatType: "mp3",
            bitrate: "320k",
            sponsorblock: true,
            cookiesBrowser: "chrome",
            normalize: true,
            embedLyrics: true);

        Assert.Contains("--concurrent-fragments", args);
        Assert.Contains("--embed-thumbnail", args);
        Assert.Contains("--embed-metadata", args);
        Assert.Contains("--audio-format", args);
        Assert.Contains("mp3", args);
        Assert.Contains("--audio-quality", args);
        Assert.Contains("320k", args);
        Assert.Contains("--sponsorblock-remove", args);
        Assert.DoesNotContain("--embed-subs", args);
        Assert.Contains("bestaudio/best/ba/b", args);
        Assert.DoesNotContain("bestaudio/best/ba/b/*", args);
    }

    [Fact]
    public void Build_WavOmitsEmbedThumbnail_AndMp4IncludesEmbedSubs()
    {
        var wavArgs = YtDlpArgumentBuilder.Build(formatType: "wav", embedLyrics: true);
        Assert.DoesNotContain("--embed-thumbnail", wavArgs);
        Assert.DoesNotContain("--convert-thumbnails", wavArgs);
        Assert.DoesNotContain("--embed-subs", wavArgs);

        var mp4Args = YtDlpArgumentBuilder.Build(formatType: "mp4", embedLyrics: true);
        Assert.Contains("--embed-thumbnail", mp4Args);
        Assert.Contains("--embed-subs", mp4Args);
        Assert.Contains("es.*,en.*,-live_chat", mp4Args);
    }

    [Theory]
    [InlineData("mp3", true)]
    [InlineData("m4a", true)]
    [InlineData("opus", true)]
    [InlineData("flac", false)]
    [InlineData("wav", false)]
    [InlineData("mp4", false)]
    public void Build_OnlyIncludesAudioQualityBitrate_ForLossyFormats(string formatType, bool expectBitrateArg)
    {
        Assert.Equal(expectBitrateArg, Constants.SupportsBitrate(formatType));

        var args = YtDlpArgumentBuilder.Build(formatType: formatType, bitrate: "192k");
        if (expectBitrateArg)
        {
            Assert.Contains("--audio-quality", args);
            Assert.Contains("192k", args);
        }
        else
        {
            Assert.DoesNotContain("--audio-quality", args);
            Assert.DoesNotContain("192k", args);
        }
    }

    [Fact]
    public void ScoreResult_PrioritizesTopicAndAudioTags()
    {
        var highQualityEntry = new DownloadEntry
        {
            Title = "Song Title (Audio)",
            Uploader = "Artist - Topic"
        };

        var lowQualityEntry = new DownloadEntry
        {
            Title = "Song Title (Official Music Video 4K)",
            Uploader = "Random Uploader"
        };

        var scoreHigh = MetadataHelpers.Score(highQualityEntry);
        var scoreLow = MetadataHelpers.Score(lowQualityEntry);

        Assert.True(scoreHigh > scoreLow);
    }

    [Theory]
    [InlineData("01 - Artist Name - Track Title.mp3", "Track Title", "Artist Name")]
    [InlineData("Artist Name - Track Title.mp3", "Track Title", "Artist Name")]
    [InlineData("SingleTrack.mp3", "SingleTrack", "")]
    public void ExtractTitleArtistFromFilename_ExtractsProperly(string filename, string expectedTitle, string expectedArtist)
    {
        var (title, artist) = MetadataHelpers.ExtractTitleArtist(filename);
        Assert.Equal(expectedTitle, title);
        Assert.Equal(expectedArtist, artist);
    }

    [Fact]
    public async System.Threading.Tasks.Task ResolveBatchEntriesChannelAsync_ProcessesItemsCorrectly()
    {
        var rawList = new[]
        {
            "https://music.youtube.com/watch?v=mock1",
            "https://music.youtube.com/watch?v=mock2"
        };

        var results = new System.Collections.Generic.List<DownloadEntry>();
        await foreach (var item in MetadataService.ResolveBatchEntriesChannelAsync(rawList, maxParallelism: 2))
        {
            results.Add(item);
        }

        Assert.Equal(2, results.Count);
        Assert.Equal("https://music.youtube.com/watch?v=mock1", results[0].Url);
        Assert.Equal("https://music.youtube.com/watch?v=mock2", results[1].Url);
    }

    [Theory]
    [InlineData("[download] Destination: C:\\Music\\Song.webm", "C:\\Music\\Song.webm")]
    [InlineData("[download] C:\\Music\\Song.mp3 has already been downloaded", "C:\\Music\\Song.mp3")]
    [InlineData("[ExtractAudio] Destination: C:\\Music\\Song.mp3", "C:\\Music\\Song.mp3")]
    [InlineData("[EmbedThumbnail] Adding thumbnail to \"C:\\Music\\Song.mp3\"", "C:\\Music\\Song.mp3")]
    [InlineData("[Merger] Merging formats into \"C:\\Music\\Song.mkv\"", "C:\\Music\\Song.mkv")]
    public void TryExtractFilePathFromLine_ExtractsResolvedPath(string line, string expectedPath)
    {
        var extracted = DownloadEngine.TryExtractFilePathFromLine(line);
        Assert.Equal(expectedPath, extracted);
    }

    [Fact]
    public void DownloadWithRetry_DoesNotRetryNonRetryableError()
    {
        int attempts = 0;
        var ok = DownloadEngine.DownloadWithRetry((ct, log, prog) =>
        {
            attempts++;
            throw new NonRetryableDownloadError("HTTP Error 404: Not Found");
        });

        Assert.False(ok);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void ResolveDownloadOutcome_RecoversFromNonFatalExitCode1_WhenAudioFileIsValid()
    {
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"CazadorTest_Exit1_{System.Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        try
        {
            var mp3Path = System.IO.Path.Combine(tempDir, "song.mp3");
            System.IO.File.WriteAllBytes(mp3Path, new byte[2048]);
            var webmPath = System.IO.Path.Combine(tempDir, "song.webm");

            // Exit 1 with valid converted mp3 on disk -> recovers cleanly
            var recovered = DownloadEngine.ResolveDownloadOutcome(
                exitCode: 1,
                finalFilepath: webmPath,
                outputTemplate: System.IO.Path.Combine(tempDir, "%(title)s.%(ext)s"),
                formatType: "mp3",
                nonRetryableFound: false,
                mediaIntegrityValidator: _ => true);

            Assert.Equal(0, recovered.EffectiveExitCode);
            Assert.Equal(mp3Path, recovered.ResolvedFilePath);
            Assert.True(recovered.RecoveredFromNonFatalExit);

            // Exit 1 when media validator rejects file -> stays failed
            var corrupt = DownloadEngine.ResolveDownloadOutcome(
                exitCode: 1,
                finalFilepath: mp3Path,
                outputTemplate: mp3Path,
                formatType: "mp3",
                nonRetryableFound: false,
                mediaIntegrityValidator: _ => false);

            Assert.Equal(1, corrupt.EffectiveExitCode);
            Assert.False(corrupt.RecoveredFromNonFatalExit);

            // Exit 1 when nonRetryableFound -> never recovers
            var nonRetryable = DownloadEngine.ResolveDownloadOutcome(
                exitCode: 1,
                finalFilepath: mp3Path,
                outputTemplate: mp3Path,
                formatType: "mp3",
                nonRetryableFound: true,
                mediaIntegrityValidator: _ => true);

            Assert.Equal(1, nonRetryable.EffectiveExitCode);
            Assert.False(nonRetryable.RecoveredFromNonFatalExit);

            // Exit 1 when .part sibling still exists -> stays failed
            var partPath = mp3Path + ".part";
            System.IO.File.WriteAllBytes(partPath, new byte[64]);
            var incomplete = DownloadEngine.ResolveDownloadOutcome(
                exitCode: 1,
                finalFilepath: mp3Path,
                outputTemplate: mp3Path,
                formatType: "mp3",
                nonRetryableFound: false,
                mediaIntegrityValidator: _ => true);

            Assert.Equal(1, incomplete.EffectiveExitCode);
            Assert.False(incomplete.RecoveredFromNonFatalExit);
        }
        finally
        {
            try { System.IO.Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void DownloadItem_PropagatesOperationCanceledException_InsteadOfSwallowing()
    {
        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<System.OperationCanceledException>(() =>
            DownloadEngine.DownloadItem(
                "https://music.youtube.com/watch?v=dQw4w9WgXcQ",
                System.IO.Path.GetTempPath(),
                cancelEvent: cts.Token));
    }
}
