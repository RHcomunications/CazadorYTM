namespace CazadorYTM.Tests;

using System;
using System.IO;
using CazadorYTM.Core.Services;
using Xunit;

public class DownloadDiagnosticTests
{
    [Fact]
    public void BuildDownloadDiagnosticReport_RedactsCookiesTokensProxyAndUserProfile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_diag_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var rawStderr = string.Join("\n", new[]
            {
                ".youtube.com\tTRUE\t/\tTRUE\t1800000000\tLOGIN_INFO\tsecret_login_token",
                "Cookie: SAPISID=abc123; SID=xyz789",
                "Authorization: Bearer super_secret_bearer",
                "Proxy: http://user:pass@proxy.example.com:8080",
                "File: C:\\Users\\TestUser\\Music\\song.mp3"
            });

            var report = DiagnosticReportService.BuildDownloadDiagnosticReport(
                commandLine: "yt-dlp --cookies C:\\Users\\TestUser\\cookies.txt --proxy http://u:p@host:8080 https://example.com",
                exitCode: 1,
                timedOut: false,
                canceled: false,
                duration: TimeSpan.FromMilliseconds(1250),
                capturedStdout: "[download] Destination: C:\\Users\\TestUser\\Music\\song.mp3",
                capturedStderr: rawStderr,
                extractedFilePath: "C:\\Users\\TestUser\\Music\\song.mp3",
                candidatePaths: new[] { "C:\\Users\\TestUser\\Music\\song.mp3" },
                diskChecks: new[] { "exists=true, size=1024" },
                baseDir: tempDir,
                summaryLine: "Exit 1 con archivo válido");

            Assert.DoesNotContain("secret_login_token", report);
            Assert.DoesNotContain("abc123", report);
            Assert.DoesNotContain("xyz789", report);
            Assert.DoesNotContain("super_secret_bearer", report);
            Assert.DoesNotContain("user:pass@", report);
            Assert.DoesNotContain("u:p@", report);
            Assert.Contains("<redacted>", report);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void WriteDownloadDiagnosticFile_FallsBackWhenTargetFolderUnwritable()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_diag_fb_{Guid.NewGuid():N}");
        var fallbackDir = Path.Combine(tempDir, "fallback");
        var blockerFile = Path.Combine(tempDir, "not_a_folder");
        Directory.CreateDirectory(tempDir);
        File.WriteAllText(blockerFile, "blocker");
        try
        {
            var writtenPath = DiagnosticReportService.WriteDownloadDiagnosticFile(
                targetFolder: blockerFile,
                content: "diagnostic content",
                fallbackDir: fallbackDir);

            Assert.NotNull(writtenPath);
            Assert.Equal(Path.Combine(fallbackDir, DiagnosticReportService.DownloadDiagnosticFilename), writtenPath);
            Assert.True(File.Exists(writtenPath));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void YtDlpArgumentBuilder_DiagnosticVerbose_SwitchesNoWarningsToVerbose()
    {
        var normal = YtDlpArgumentBuilder.Build(formatType: "mp3", diagnosticVerbose: false);
        Assert.Contains("--no-warnings", normal);
        Assert.DoesNotContain("--verbose", normal);

        var verbose = YtDlpArgumentBuilder.Build(formatType: "mp3", diagnosticVerbose: true);
        Assert.DoesNotContain("--no-warnings", verbose);
        Assert.Contains("--verbose", verbose);
    }

    [Fact]
    public void YtDlpArgumentBuilder_FormatArgsForLog_RedactsCookiesAndProxyCredentials()
    {
        var args = new[]
        {
            "--cookies", @"C:\Users\Alice\cookies.txt",
            "--proxy", "http://alice:secret@proxy.local:8080",
            "--newline"
        };

        var formatted = YtDlpArgumentBuilder.FormatArgsForLog(args);

        Assert.DoesNotContain("cookies.txt", formatted);
        Assert.DoesNotContain("alice:secret@", formatted);
        Assert.Contains("--cookies <redacted>", formatted);
        Assert.Contains("--newline", formatted);
    }

    [Fact]
    public void DownloadErrorClassifier_ExitMinus999_IsTimeoutNotNetworkError()
    {
        var classified = DownloadErrorClassifier.Classify(null, -999);
        Assert.Equal(DownloadErrorCategory.Timeout, classified.Category);
    }

    [Fact]
    public void DownloadErrorClassifier_SecondaryThumbnail404_NotMisclassifiedAsVideoUnavailable()
    {
        var classified = DownloadErrorClassifier.Classify(
            "ERROR: Unable to download video thumbnail: HTTP Error 404: Not Found",
            exitCode: 1);

        Assert.NotEqual(DownloadErrorCategory.VideoUnavailableOrPrivate, classified.Category);
    }
}
