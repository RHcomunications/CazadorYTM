namespace CazadorYTM.Core.Models;

public class DownloadResult
{
    public string Status { get; set; } = "completed";
    public string? TargetFolder { get; set; }
    public string? FilePath { get; set; }
    public int Total { get; set; } = 1;
    public string? Error { get; set; }
    public string? ErrorMessage { get => Error; set => Error = value; }
    public string? TechnicalDetail { get; set; }
    public int ExitCode { get; set; }
    public Services.DownloadErrorCategory ErrorCategory { get; set; } = Services.DownloadErrorCategory.Unknown;
    public bool RecoveredFromNonFatalExit { get; set; }
    public bool TimedOut { get; set; }
    public string? DiagnosticFilePath { get; set; }
    public bool Success { get => Status == "completed" && string.IsNullOrEmpty(Error); set => Status = value ? "completed" : "error"; }
}