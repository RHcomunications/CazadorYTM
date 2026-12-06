namespace CazadorYTM.Gui.Tests;

using System;
using System.IO;
using CazadorYTM.Gui.Services;
using Xunit;

[Collection("WPF")]
public class LogExportPrivacyTests
{
    [Fact]
    public void LogService_ExportLogs_SanitizesSensitiveTokensAndUserProfile()
    {
        var exportDir = Path.Combine(Path.GetTempPath(), $"cazador_t6_{Guid.NewGuid():N}");
        Directory.CreateDirectory(exportDir);
        var exportFile = Path.Combine(exportDir, "exported.txt");

        try
        {
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var marker = $"T6Marker_{Guid.NewGuid():N}";
            LogService.Instance.Info($"{marker} {{\"SAPISID\":\"t6_secret_val\"}} path={userProfile}\\cookies.txt");

            var ok = LogService.Instance.ExportLogs(exportFile);
            Assert.True(ok);
            Assert.True(File.Exists(exportFile));

            var exported = File.ReadAllText(exportFile);
            Assert.Contains(marker, exported);
            Assert.DoesNotContain("t6_secret_val", exported);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                Assert.DoesNotContain(userProfile, exported, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            try { Directory.Delete(exportDir, true); } catch { }
        }
    }
}
