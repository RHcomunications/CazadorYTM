namespace CazadorYTM.Core.Services;

using System;
using System.IO;
using System.Text.RegularExpressions;
using CazadorYTM.Core.Models;

public static class MetadataHelpers
{
    private static bool ContainsWord(string text, string pattern) =>
        Regex.IsMatch(text, $@"\b(?:{pattern})\b", RegexOptions.IgnoreCase);

    public static int Score(DownloadEntry entry)
    {
        var title = entry.Title ?? "";
        var uploader = entry.Uploader ?? "";
        var score = 0;

        if (uploader.Contains(" - Topic", StringComparison.OrdinalIgnoreCase)) score += 50;
        if (title.Contains(" - Topic", StringComparison.OrdinalIgnoreCase)) score += 40;
        if (title.Contains("(Audio)", StringComparison.OrdinalIgnoreCase) || title.Contains("[Audio]", StringComparison.OrdinalIgnoreCase) || title.EndsWith(" - Audio", StringComparison.OrdinalIgnoreCase)) score += 35;
        if (ContainsWord(title, "Official Audio|Audio Oficial")) score += 30;
        if (ContainsWord(uploader, "VEVO|Official")) score += 20;

        if (ContainsWord(title, "Official Music Video|Video Oficial|Video Clip")) score -= 10;
        if (ContainsWord(title, "Live|En Vivo|Concert")) score -= 20;
        if (ContainsWord(title, "Cover|Tribute")) score -= 30;
        if (ContainsWord(title, "Remix|Mix|Mashup")) score -= 15;
        if (ContainsWord(title, "Karaoke|Instrumental")) score -= 25;
        if (ContainsWord(title, "Teaser|Trailer|Preview|Behind The Scenes")) score -= 50;

        return score;
    }

    public static (string title, string artist) ExtractTitleArtist(string filename)
    {
        var stem = Path.GetFileNameWithoutExtension(filename);
        // Solo quitar prefijos de pista (1-2 dígitos seguidos de '.', '-' o ')' y espacio)
        // para no mutilar títulos numéricos como "7 Rings", "99 Problems" o "1979 - Smashing Pumpkins".
        stem = Regex.Replace(stem, @"^\d{1,2}\s*[\.\-\)]\s+", "");

        foreach (var pattern in Constants.TitleCleaningPatterns)
        {
            stem = Regex.Replace(stem, pattern, "", RegexOptions.IgnoreCase);
        }

        var parts = stem.Split(new[] { " - ", " _ ", " – " }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
        {
            var title = string.Join(" - ", parts[1..]).Trim();
            return (title, parts[0].Trim());
        }

        return (stem.Trim(), "");
    }

    public static string CleanTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        var cleaned = title;
        foreach (var pattern in Constants.TitleCleaningPatterns)
        {
            cleaned = Regex.Replace(cleaned, pattern, "", RegexOptions.IgnoreCase);
        }
        return cleaned.Trim();
    }
}
