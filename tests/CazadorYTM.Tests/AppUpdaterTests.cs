namespace CazadorYTM.Tests;

using Xunit;
using CazadorYTM.Core.Services;

public class AppUpdaterTests
{
    [Theory]
    [InlineData("1.2.0", "1.2.0", false)]
    [InlineData("1.2.1", "1.2.0", true)]
    [InlineData("1.1.0", "1.2.0", false)]
    [InlineData("1.2.0", "1.1.0", true)]
    [InlineData("2.0.0", "1.9.9", true)]
    [InlineData("1.1.1", "1.1.0", true)]
    [InlineData("v1.2.0", "v1.1.0", true)]
    [InlineData("1.1.0", "1.1.0", false)]
    [InlineData("1.1.0", "1.1", false)]
    [InlineData("1.1", "1.1.0", false)]
    [InlineData("1.0.9", "1.1.0", false)]
    [InlineData("1.1", "1.1", false)]
    [InlineData("1.2", "1.1", true)]
    [InlineData("1.6.4-rc.1", "1.6.4", false)]
    [InlineData("1.6.4", "1.6.4-beta.1", true)]
    [InlineData("1.6.4+build.5", "1.6.4", false)]
    public void IsRemoteVersionNewer_EvaluatesCorrectly(string remote, string local, bool expected)
    {
        var result = AppUpdaterService.IsRemoteVersionNewer(remote, local);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void FormatReleaseNotesForDisplay_CleansMarkdown()
    {
        var markdown = "## Título\n\n- **Elemento**: `código`";
        var cleaned = AppUpdaterService.FormatReleaseNotesForDisplay(markdown);
        Assert.DoesNotContain("##", cleaned);
        Assert.DoesNotContain("**", cleaned);
        Assert.DoesNotContain("`", cleaned);
        Assert.Contains("• Elemento: código", cleaned);
    }

    [Fact]
    public void GenerateUpdateBatchScript_ContainsTimeoutAndFallbackKill()
    {
        var src = "C:\\Temp\\Source";
        var dst = "C:\\App";
        var script = AppUpdaterService.GenerateUpdateBatchScript(src, dst);

        Assert.Contains("set RETRIES=0", script);
        Assert.Contains("if %RETRIES% geq 30", script);
        Assert.Contains("taskkill /F /IM CazadorYTM.Gui.exe", script);
        Assert.Contains("xcopy \"C:\\Temp\\Source\\*\" \"C:\\App\\\"", script);
        Assert.Contains("CazadorYTM_update_error.log", script);
    }

    [Fact]
    public void GenerateUpdateBatchScript_WithTempRoot_ContainsSelfCleanup()
    {
        var src = "C:\\Temp\\Source";
        var dst = "C:\\App";
        var tempRoot = "C:\\Temp\\CazadorYTM_Update";
        var script = AppUpdaterService.GenerateUpdateBatchScript(src, dst, tempRoot);

        Assert.Contains("rd /s /q \"C:\\Temp\\CazadorYTM_Update\"", script);
        Assert.DoesNotContain("rd /s /q \\\"", script);
    }

    [Fact]
    public void GenerateUpdateBatchScript_ExecutesCleanlyWithAccentsAndSpacesAndNoBom()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            return;
        }

        var root = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"CazadorYTM Actualización Músicá {System.Guid.NewGuid():N}");
        var src = System.IO.Path.Combine(root, "origen canción");
        var dst = System.IO.Path.Combine(root, "destino música");
        System.IO.Directory.CreateDirectory(src);
        System.IO.Directory.CreateDirectory(dst);

        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(src, "nuevo_archivo.txt"), "actualizado-ok");
            var script = AppUpdaterService.GenerateUpdateBatchScript(src, dst, tempRoot: null);
            var batPath = System.IO.Path.Combine(root, "apply_update.bat");
            System.IO.File.WriteAllText(batPath, script, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var bytes = System.IO.File.ReadAllBytes(batPath);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/s /c \"\"{batPath}\"\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = root
            };

            using var proc = System.Diagnostics.Process.Start(psi)!;
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            Assert.True(proc.WaitForExit(15000));
            Assert.True(proc.ExitCode == 0, $"ExitCode={proc.ExitCode}; stdout={stdout}; stderr={stderr}");
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(dst, "nuevo_archivo.txt")));
            Assert.Equal("actualizado-ok", System.IO.File.ReadAllText(System.IO.Path.Combine(dst, "nuevo_archivo.txt")));
        }
        finally
        {
            try { if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void CleanStaleUpdateArtifacts_DeletesTargetDirectory()
    {
        var tempFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CazadorTest_UpdateArtifact_" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(tempFolder);
        System.IO.File.WriteAllText(System.IO.Path.Combine(tempFolder, "dummy.zip"), "test");

        var result = AppUpdaterService.CleanStaleUpdateArtifacts(tempFolder);

        Assert.True(result);
        Assert.False(System.IO.Directory.Exists(tempFolder));
    }
}
