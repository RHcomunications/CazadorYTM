namespace CazadorYTM.Core.Services;

using System;
using System.IO;
using System.Linq;

public static class BinaryUpdateHelpers
{
    public static void SafeReplaceFile(string sourcePath, string targetPath)
    {
        var targetDir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
            Directory.CreateDirectory(targetDir);

        if (File.Exists(targetPath))
        {
            try
            {
                File.Replace(sourcePath, targetPath, null);
                return;
            }
            catch
            {
                var oldPath = targetPath + ".old";
                if (File.Exists(oldPath))
                {
                    try { File.Delete(oldPath); }
                    catch { }
                }
                File.Move(targetPath, oldPath, overwrite: true);
                try
                {
                    File.Move(sourcePath, targetPath, overwrite: true);
                }
                catch
                {
                    if (!File.Exists(targetPath) && File.Exists(oldPath))
                    {
                        try { File.Move(oldPath, targetPath); } catch { }
                    }
                    throw;
                }

                if (File.Exists(oldPath))
                {
                    try { File.Delete(oldPath); } catch { }
                }
            }
        }
        else
        {
            File.Move(sourcePath, targetPath);
        }
    }

    public static void SafeCopyFile(string sourcePath, string targetPath)
    {
        var targetDir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
            Directory.CreateDirectory(targetDir);

        var stagedPath = targetPath + ".new";
        try
        {
            File.Copy(sourcePath, stagedPath, overwrite: true);
            SafeReplaceFile(stagedPath, targetPath);
        }
        catch
        {
            if (File.Exists(stagedPath))
            {
                try { File.Delete(stagedPath); } catch { }
            }
            throw;
        }
    }

    public static int CompareVersionStrings(string remote, string local)
    {
        try
        {
            static (int[] Core, string? Prerelease) Parse(string raw)
            {
                var cleaned = (raw ?? string.Empty).Trim();
                if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase) &&
                    cleaned.Length > 1 && char.IsDigit(cleaned[1]))
                {
                    cleaned = cleaned[1..];
                }

                string? prerelease = null;
                var dashIdx = cleaned.IndexOf('-');
                if (dashIdx >= 0 && dashIdx + 1 < cleaned.Length && char.IsLetter(cleaned[dashIdx + 1]))
                {
                    prerelease = cleaned[(dashIdx + 1)..];
                    cleaned = cleaned[..dashIdx];
                }
                else
                {
                    cleaned = cleaned.Replace("-", ".");
                }

                var parts = cleaned
                    .Split('.', StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => int.TryParse(p, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0)
                    .ToArray();

                return (parts, prerelease);
            }

            var (partsR, preR) = Parse(remote);
            var (partsL, preL) = Parse(local);

            var maxLen = Math.Max(partsR.Length, partsL.Length);
            for (var i = 0; i < maxLen; i++)
            {
                var vr = i < partsR.Length ? partsR[i] : 0;
                var vl = i < partsL.Length ? partsL[i] : 0;
                if (vr > vl) return 1;
                if (vr < vl) return -1;
            }

            if (preR is null && preL is not null) return 1;
            if (preR is not null && preL is null) return -1;
            if (preR is not null && preL is not null)
            {
                return Math.Sign(string.Compare(preR, preL, StringComparison.OrdinalIgnoreCase));
            }

            return 0;
        }
        catch
        {
            return string.Compare(remote, local, StringComparison.OrdinalIgnoreCase);
        }
    }
}
