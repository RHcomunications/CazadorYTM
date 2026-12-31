namespace CazadorYTM.Gui.Tests;

using System;
using System.IO;
using CazadorYTM.Gui.Services;
using Xunit;

public class LogServiceFallbackTests
{
    [Fact]
    public void Log_WhenPrimaryPathUnwritable_SwitchesToFallbackAndNotifiesOnce()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_log_fb_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var blockerDir = Path.Combine(tempDir, "blocker");
        File.WriteAllText(blockerDir, "not a directory");
        var primaryPath = Path.Combine(blockerDir, "casador.log");
        var fallbackPath = Path.Combine(tempDir, "fallback", "casador.log");
        var warnings = 0;

        try
        {
            var service = new LogService(primaryPath, fallbackPath, _ => warnings++);
            service.Info("first message");
            service.Error("second message");

            Assert.True(service.UsingFallbackLog);
            Assert.Equal(fallbackPath, service.GetLogFilePath());
            Assert.Equal(1, warnings);
            Assert.True(File.Exists(fallbackPath));
            var text = service.GetAllLogsText();
            Assert.Contains("first message", text);
            Assert.Contains("second message", text);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
