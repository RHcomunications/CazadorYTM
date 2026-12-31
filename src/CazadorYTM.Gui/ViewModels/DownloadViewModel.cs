namespace CazadorYTM.Gui.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CazadorYTM.Core;
using CazadorYTM.Core.Models;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.Services;

public enum DownloadTaskPhase
{
    Idle,
    Analyzing,
    Downloading,
    PostProcessing,
    Completed,
    Error
}

public partial class DownloadViewModel : ObservableObject, IDisposable
{
    private readonly AppConfig _config;
    private readonly HistoryManager _historyManager;
    private CancellationTokenSource? _downloadCts;
    private bool _isRadarImport;
    private bool _disposed;
    private int _operationActive;

    [ObservableProperty]
    private string _inputText = string.Empty;

    [ObservableProperty]
    private string _selectedFormat = "mp3";

    [ObservableProperty]
    private string _selectedBitrate = "320K";

    public bool IsBitrateApplicable => Constants.SupportsBitrate(SelectedFormat);

    public string BitrateHelpText => IsBitrateApplicable
        ? string.Empty
        : LocalizationService.Instance["BitrateNotApplicableReason"];

    public string BitrateUnavailableNotice => BitrateHelpText;

    partial void OnSelectedFormatChanged(string value)
    {
        OnPropertyChanged(nameof(IsBitrateApplicable));
        OnPropertyChanged(nameof(BitrateHelpText));
        OnPropertyChanged(nameof(BitrateUnavailableNotice));
    }

    [ObservableProperty]
    private int _selectedConcurrent = 3;

    [ObservableProperty]
    private string _selectedBrowser = "Ninguno";

    [ObservableProperty]
    private bool _isSponsorBlock = true;

    [ObservableProperty]
    private bool _isNormalize = true;

    [ObservableProperty]
    private bool _isEmbedLyrics = false;

    [ObservableProperty]
    private bool _isEnumerate = false;

    [ObservableProperty]
    private string _destinationFolder = string.Empty;

    [ObservableProperty]
    private bool _isBusy = false;

    [ObservableProperty]
    private double _progressPercentage = 0;

    [ObservableProperty]
    private string _progressDetail = string.Empty;

    [ObservableProperty]
    private string _statusText = "Listo para descargar";

    [ObservableProperty]
    private string _selectedSearchSource = "YouTube Music";

    [ObservableProperty]
    private bool _isClipboardMonitorEnabled = false;

    [ObservableProperty]
    private bool _hasActiveBatchSlots = false;

    [ObservableProperty]
    private DownloadTaskPhase _currentPhase = DownloadTaskPhase.Idle;

    [ObservableProperty]
    private string _lastErrorTechnicalDetail = string.Empty;

    [ObservableProperty]
    private bool _hasErrorDetails = false;

    [ObservableProperty]
    private string _lastDiagnosticFilePath = string.Empty;

    [ObservableProperty]
    private bool _hasDiagnosticFile = false;

    [RelayCommand]
    private void ShowErrorDetails()
    {
        if (string.IsNullOrWhiteSpace(LastErrorTechnicalDetail))
        {
            return;
        }

        var loc = LocalizationService.Instance;
        DialogService.Instance.ShowMessage(
            LastErrorTechnicalDetail,
            loc["DownloadErrorDetailsTitle"],
            MessageBoxImage.Information);
    }

    [RelayCommand]
    private void OpenDiagnosticFile()
    {
        if (string.IsNullOrWhiteSpace(LastDiagnosticFilePath) || !File.Exists(LastDiagnosticFilePath))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = LastDiagnosticFilePath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn($"No se pudo abrir el archivo de diagnóstico: {ex.Message}");
        }
    }

    public ObservableCollection<string> Formats { get; } = new(Constants.FormatsDisplay);
    public ObservableCollection<string> Bitrates { get; } = new(Constants.Bitrates);
    public ObservableCollection<int> ConcurrencyOptions { get; } = new(Constants.MaxConcurrentValues);
    public ObservableCollection<string> Browsers { get; } = new(Constants.Browsers);
    public ObservableCollection<string> SearchSources { get; } = new(Constants.SearchSources);
    public ObservableCollection<ActiveDownloadSlot> ActiveSlots { get; } = new();

    private readonly ClipboardLinkMonitor _clipboardMonitor;

    public DownloadViewModel() : this(null)
    {
    }

    public DownloadViewModel(string? configPath)
    {
        _config = new AppConfig(configPath);
        _historyManager = new HistoryManager();

        var preferences = DownloadPreferences.Load(
            _config,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), Constants.MultiDownloadFolder));

        _selectedFormat = preferences.Format;
        _selectedBitrate = preferences.Bitrate;
        _selectedConcurrent = preferences.Concurrent;
        _selectedBrowser = preferences.Browser;
        _isSponsorBlock = preferences.SponsorBlock;
        _isNormalize = preferences.Normalize;
        _isEmbedLyrics = preferences.EmbedLyrics;
        _isEnumerate = preferences.Enumerate;
        _isClipboardMonitorEnabled = preferences.ClipboardMonitor;
        _destinationFolder = preferences.DestinationFolder;
        _statusText = LocalizationService.Instance["DownloadStatusReady"];

        Directory.CreateDirectory(_destinationFolder);

        _clipboardMonitor = new ClipboardLinkMonitor(
            () => Clipboard.ContainsText() ? Clipboard.GetText() : null,
            OnClipboardLinkDetected,
            () => IsClipboardMonitorEnabled && !IsBusy);
        if (_isClipboardMonitorEnabled)
        {
            _clipboardMonitor.Start();
        }
    }

    partial void OnIsClipboardMonitorEnabledChanged(bool value)
    {
        if (value)
            _clipboardMonitor.Start();
        else
            _clipboardMonitor.Stop();

        SavePreferences();
    }

    partial void OnIsBusyChanged(bool value)
    {
        SearchAndAnalyzeCommand.NotifyCanExecuteChanged();
        SubmitInputCommand.NotifyCanExecuteChanged();
        StartDownloadCommand.NotifyCanExecuteChanged();
        LoadListFileCommand.NotifyCanExecuteChanged();
    }

    private bool CanStartOperation() => !IsBusy;

    /// <summary>
    /// Marca el inicio de una operación de descarga/análisis. Devuelve <c>false</c>
    /// si ya hay una en curso, evitando que se reemplace el CTS activo.
    /// </summary>
    private bool TryBeginOperation()
    {
        if (Interlocked.CompareExchange(ref _operationActive, 1, 0) != 0)
        {
            return false;
        }

        IsBusy = true;
        CurrentPhase = DownloadTaskPhase.Analyzing;
        return true;
    }

    private void EndOperation()
    {
        Interlocked.Exchange(ref _operationActive, 0);
        IsBusy = false;
        if (CurrentPhase != DownloadTaskPhase.Error && CurrentPhase != DownloadTaskPhase.Completed)
        {
            CurrentPhase = DownloadTaskPhase.Idle;
        }
    }

    private void OnClipboardLinkDetected(string url)
    {
        if (!string.IsNullOrWhiteSpace(InputText)) return;

        InputText = url;
        NotificationService.Instance.Notify(LocalizationService.Instance["TitleClipboard"], LocalizationService.Instance["MsgClipboardLinkPasted"], NotificationType.Info);
    }

    public void SetInputFromRadar(string target)
    {
        InputText = target;
        _isRadarImport = true;
    }

    private string? ResolveCookiesPath()
    {
        var path = _config.Get("cookies_path", Helpers.GetDefaultCookiesPath());
        return !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? path : null;
    }

    private string? ResolveProxy()
    {
        var proxy = _config.Get("proxy", "").Trim();
        return string.IsNullOrWhiteSpace(proxy) ? null : proxy;
    }

    public void ReloadPreferences()
    {
        _config.Load();
        var preferences = DownloadPreferences.Load(
            _config,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), Constants.MultiDownloadFolder));

        SelectedFormat = preferences.Format;
        SelectedBitrate = preferences.Bitrate;
        SelectedConcurrent = preferences.Concurrent;
        SelectedBrowser = preferences.Browser;
        IsSponsorBlock = preferences.SponsorBlock;
        IsNormalize = preferences.Normalize;
        IsEmbedLyrics = preferences.EmbedLyrics;
        IsEnumerate = preferences.Enumerate;
        DestinationFolder = preferences.DestinationFolder;
        IsClipboardMonitorEnabled = preferences.ClipboardMonitor;

        if (!string.IsNullOrWhiteSpace(DestinationFolder))
        {
            try { Directory.CreateDirectory(DestinationFolder); } catch { }
        }
    }

    private void SavePreferences()
    {
        DownloadPreferences.Save(_config, new DownloadPreferencesState(
            SelectedFormat,
            SelectedBitrate,
            SelectedConcurrent,
            SelectedBrowser,
            IsSponsorBlock,
            IsNormalize,
            IsEmbedLyrics,
            IsEnumerate,
            DestinationFolder,
            IsClipboardMonitorEnabled));
    }

    [RelayCommand]
    private void SelectDestinationFolder()
    {
        var folder = DialogService.Instance.SelectFolder(DestinationFolder);
        if (!string.IsNullOrEmpty(folder))
        {
            DestinationFolder = folder;
            SavePreferences();
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public async Task LoadListFile()
    {
        var file = DialogService.Instance.SelectFile("Archivos de lista (*.txt;*.csv)|*.txt;*.csv|Todos los archivos (*.*)|*.*");
        if (string.IsNullOrEmpty(file) || !File.Exists(file)) return;

        await LoadListFileFromPath(file);
    }

    public async Task LoadListFileFromPath(string file)
    {
        if (!TryBeginOperation()) return;

        try
        {
            if (new FileInfo(file).Length > 10 * 1024 * 1024)
            {
                DialogService.Instance.ShowMessage("La lista supera el tamaño máximo permitido (10 MB).", LocalizationService.Instance["TitleWarning"], MessageBoxImage.Warning);
                return;
            }

            var content = File.ReadAllText(file);
            var tracks = Parsers.ParseSongList(content);
            if (!tracks.Any())
            {
                DialogService.Instance.ShowMessage(LocalizationService.Instance["DownloadMsgNoValidSongs"], LocalizationService.Instance["TitleWarning"], MessageBoxImage.Warning);
                return;
            }

            var entries = tracks.Select(t => new DownloadEntry
            {
                Title = t,
                Url = Helpers.IsUrl(t) ? t : null
            }).ToList();

            var playlistName = Path.GetFileNameWithoutExtension(file);
            var selected = DialogService.Instance.ShowTrackSelectionDialog(Path.GetFileName(file), $"Lista de {entries.Count} canciones", entries);
            if (selected != null && selected.Any())
            {
                await StartBatchDownloadAsync(selected, playlistName);
            }
        }
        catch (Exception ex)
        {
            DialogService.Instance.ShowMessage(string.Format(LocalizationService.Instance["DownloadMsgReadListFailed"], ex.Message), LocalizationService.Instance["TitleError"], MessageBoxImage.Error);
        }
        finally
        {
            EndOperation();
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task SearchAndAnalyze()
    {
        if (string.IsNullOrWhiteSpace(InputText))
        {
            DialogService.Instance.ShowMessage(LocalizationService.Instance["DownloadMsgEnterSearch"], LocalizationService.Instance["TitleWarning"], MessageBoxImage.Warning);
            return;
        }

        if (!TryBeginOperation()) return;

        StatusText = LocalizationService.Instance["DownloadStatusAnalyzing"];
        LogService.Instance.Info($"Búsqueda iniciada para: {Helpers.SanitizeLogMessage(InputText)}");

        var fromRadar = _isRadarImport;
        _isRadarImport = false;
        var analyzeCts = new CancellationTokenSource();
        _downloadCts = analyzeCts;

        try
        {
            var isUrl = Helpers.IsUrl(InputText.Trim());
            var searchResult = await MetadataService.GetMetadataAsync(
                InputText.Trim(),
                isSearch: !isUrl,
                cookiesBrowser: SelectedBrowser,
                proxy: ResolveProxy(),
                loggerCallback: msg => LogService.Instance.Info(msg),
                cookiesPath: ResolveCookiesPath(),
                searchSource: SelectedSearchSource,
                cancellationToken: analyzeCts.Token);

            analyzeCts.Token.ThrowIfCancellationRequested();

            if (searchResult.Entries.Count == 0)
            {
                DialogService.Instance.ShowMessage(LocalizationService.Instance["DownloadMsgNoResults"], LocalizationService.Instance["TitleNoResults"], MessageBoxImage.Information);
                StatusText = LocalizationService.Instance["DownloadStatusNoResults"];
                return;
            }

            var targetFormat = SelectedFormat;
            var targetBitrate = SelectedBitrate;
            if (fromRadar)
            {
                var dialogTitle = searchResult.Entries.Count == 1
                    ? searchResult.Entries[0].Title ?? InputText.Trim()
                    : searchResult.Title ?? InputText.Trim();
                var choice = DialogService.Instance.ShowDownloadFormatDialog(
                    dialogTitle, SelectedFormat, SelectedBitrate);

                if (choice == null)
                {
                    StatusText = LocalizationService.Instance["DownloadStatusOpCanceled"];
                    return;
                }

                if (!choice.UseDefault)
                {
                    targetFormat = choice.Format;
                    targetBitrate = choice.Bitrate;
                }
            }

            if (searchResult.Type == "playlist")
            {
                var playlistTitle = string.IsNullOrWhiteSpace(searchResult.Title) ? "Lista_Descargas" : searchResult.Title;
                var selected = DialogService.Instance.ShowTrackSelectionDialog(
                    playlistTitle,
                    LocalizationService.Instance["DownloadPlaylistDetected"],
                    searchResult.Entries);

                if (selected != null && selected.Any())
                {
                    await StartBatchDownloadAsync(selected, playlistTitle, targetFormat, targetBitrate);
                }
                else
                {
                    StatusText = LocalizationService.Instance["DownloadStatusOpCanceled"];
                }
            }
            else if (searchResult.Entries.Count > 1)
            {
                var selected = DialogService.Instance.ShowTrackSelectionDialog(
                    string.Format(LocalizationService.Instance["DownloadSearchResultsFor"], InputText.Trim()),
                    LocalizationService.Instance["DownloadSearchResults"],
                    searchResult.Entries);

                if (selected != null && selected.Any())
                {
                    if (selected.Count == 1)
                    {
                        await StartSingleDownloadAsync(selected[0], targetFormat, targetBitrate);
                    }
                    else
                    {
                        await StartBatchDownloadAsync(selected, playlistTitle: null, format: targetFormat, bitrate: targetBitrate);
                    }
                }
                else
                {
                    StatusText = LocalizationService.Instance["DownloadStatusOpCanceled"];
                }
            }
            else
            {
                await StartSingleDownloadAsync(searchResult.Entries[0], targetFormat, targetBitrate);
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = LocalizationService.Instance["DownloadStatusOpCanceled"];
        }
        catch (Exception ex)
        {
            LogService.Instance.Error($"Error en análisis: {ex.Message}");
            DialogService.Instance.ShowMessage(string.Format(LocalizationService.Instance["DownloadMsgAnalyzeFailed"], ex.Message), LocalizationService.Instance["TitleError"], MessageBoxImage.Error);
            StatusText = LocalizationService.Instance["DownloadStatusAnalyzeError"];
        }
        finally
        {
            if (ReferenceEquals(_downloadCts, analyzeCts))
            {
                _downloadCts = null;
            }
            analyzeCts.Dispose();
            EndOperation();
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task SubmitInput()
    {
        if (string.IsNullOrWhiteSpace(InputText))
        {
            DialogService.Instance.ShowMessage(LocalizationService.Instance["DownloadMsgEnterSearch"], LocalizationService.Instance["TitleWarning"], MessageBoxImage.Warning);
            return;
        }

        await SearchAndAnalyze();
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task StartDownload()
    {
        await SubmitInput();
    }

    private async Task StartSingleDownloadAsync(DownloadEntry entry, string? format = null, string? bitrate = null)
    {
        var cts = new CancellationTokenSource();
        _downloadCts = cts;
        SavePreferences();

        var useFormat = format ?? SelectedFormat;
        var useBitrate = bitrate ?? SelectedBitrate;
        var query = entry.Url ?? entry.Title ?? InputText;
        var loc = LocalizationService.Instance;
        StatusText = string.Format(loc["DownloadStatusDownloading"], entry.Title ?? query);
        ProgressPercentage = 0;
        CurrentPhase = DownloadTaskPhase.Downloading;
        ProgressDetail = loc["DownloadDetailStarting"];
        LastErrorTechnicalDetail = string.Empty;
        HasErrorDetails = false;
        LastDiagnosticFilePath = string.Empty;
        HasDiagnosticFile = false;

        try
        {
            var proxy = ResolveProxy();
            var trimSilence = _config.Get("trim_silence", false);
            var lyricsFallback = _config.Get("lyrics_api_fallback", true);
            var diagnosticVerbose = _config.Get("download_diagnostic_verbose", false);

            var result = await Task.Run(() => DownloadEngine.DownloadItem(
                query,
                useFormat,
                useBitrate,
                outFolder: DestinationFolder,
                isSearch: !Helpers.IsUrl(query),
                sponsorblock: IsSponsorBlock,
                cookiesBrowser: SelectedBrowser,
                proxy: proxy,
                normalize: IsNormalize,
                embedLyrics: IsEmbedLyrics,
                cancelEvent: cts.Token,
                trimSilence: trimSilence,
                lyricsApiFallback: lyricsFallback,
                loggerCallback: msg => LogService.Instance.Info(msg),
                cookiesPath: ResolveCookiesPath(),
                isEnumerate: IsEnumerate,
                itemIndex: 0,
                searchSource: SelectedSearchSource,
                diagnosticVerbose: diagnosticVerbose,
                progressCallback: dict =>
                {
                    double pct = 0;
                    var hasPct = dict.TryGetValue("percent", out var pctStr) &&
                        double.TryParse(pctStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out pct);
                    string? eta = null;
                    string? spd = null;
                    var hasEtaSpd = dict.TryGetValue("eta", out eta) && dict.TryGetValue("speed", out spd);
                    var pctText = pctStr;

                    void ApplyProgress()
                    {
                        if (hasPct)
                        {
                            ProgressPercentage = pct;
                            CurrentPhase = pct >= 100.0
                                ? DownloadTaskPhase.PostProcessing
                                : DownloadTaskPhase.Downloading;
                        }
                        if (hasEtaSpd) ProgressDetail = string.Format(LocalizationService.Instance["DownloadProgressDetail"], pctText, spd, eta);
                    }

                    var dispatcher = Application.Current?.Dispatcher;
                    if (dispatcher != null && !dispatcher.CheckAccess())
                    {
                        dispatcher.InvokeAsync(ApplyProgress, System.Windows.Threading.DispatcherPriority.Normal);
                    }
                    else
                    {
                        ApplyProgress();
                    }
                }));

            if (cts.IsCancellationRequested)
            {
                throw new OperationCanceledException(cts.Token);
            }

            if (result.Success)
            {
                CurrentPhase = DownloadTaskPhase.Completed;
                StatusText = loc["DownloadStatusSuccess"];
                ProgressPercentage = 100;
                ProgressDetail = loc["DownloadDetailCompleted100"];
                LogService.Instance.Info($"Descarga completada: {result.FilePath}");

                _historyManager.AddEntry(new DownloadEntry
                {
                    Title = entry.Title ?? Path.GetFileNameWithoutExtension(result.FilePath),
                    Url = entry.Url ?? query,
                    Uploader = entry.Uploader,
                    Duration = entry.Duration,
                    FilePath = result.FilePath,
                    Format = useFormat,
                    Status = "OK",
                    Timestamp = DateTime.Now
                });

                NotificationService.Instance.NotifyDownloadComplete(entry.Title ?? Path.GetFileNameWithoutExtension(result.FilePath) ?? "Canción", result.FilePath ?? "");
            }
            else
            {
                CurrentPhase = DownloadTaskPhase.Error;
                var friendlyMsg = result.ErrorMessage ?? loc["DownloadErrorGeneric"];
                StatusText = string.Format(loc["DownloadErrorStatus"], friendlyMsg);
                LastErrorTechnicalDetail = result.TechnicalDetail ?? string.Empty;
                HasErrorDetails = !string.IsNullOrWhiteSpace(LastErrorTechnicalDetail);
                LastDiagnosticFilePath = result.DiagnosticFilePath ?? string.Empty;
                HasDiagnosticFile = !string.IsNullOrWhiteSpace(LastDiagnosticFilePath) && File.Exists(LastDiagnosticFilePath);
                LogService.Instance.Error(HasErrorDetails
                    ? $"Fallo de descarga: {friendlyMsg} | {LastErrorTechnicalDetail}"
                    : $"Fallo de descarga: {friendlyMsg}");
                CleanupFailedDownloadArtifacts(DestinationFolder, entry.Title);
                NotificationService.Instance.NotifyError(loc["TitleDownloadError"], friendlyMsg);
            }
        }
        catch (OperationCanceledException)
        {
            CurrentPhase = DownloadTaskPhase.Idle;
            StatusText = loc["DownloadStatusCanceled"];
            LogService.Instance.Warn("Descarga cancelada por el usuario.");
            CleanupFailedDownloadArtifacts(DestinationFolder, entry.Title);
        }
        catch (Exception ex)
        {
            CurrentPhase = DownloadTaskPhase.Error;
            var classified = DownloadErrorClassifier.Classify(ex.Message, -1);
            StatusText = string.Format(loc["DownloadErrorStatus"], classified.FriendlyMessage);
            LastErrorTechnicalDetail = classified.TechnicalDetail;
            HasErrorDetails = !string.IsNullOrWhiteSpace(LastErrorTechnicalDetail);
            LogService.Instance.Error($"Error en proceso de descarga: {classified.FriendlyMessage} | {classified.TechnicalDetail}");
            CleanupFailedDownloadArtifacts(DestinationFolder, entry.Title);
            NotificationService.Instance.NotifyError(LocalizationService.Instance["TitleDownloadError"], classified.FriendlyMessage);
        }
        finally
        {
            if (ReferenceEquals(_downloadCts, cts))
            {
                _downloadCts = null;
            }
            cts.Dispose();
        }
    }

    internal static ActiveDownloadSlot[] BuildSlotSnapshot(int count)
    {
        var waitingText = LocalizationService.Instance.Get("BatchSlotWaiting", "En espera...");
        var snapshot = new ActiveDownloadSlot[Math.Max(0, count)];
        for (int i = 0; i < snapshot.Length; i++)
        {
            snapshot[i] = new ActiveDownloadSlot
            {
                SlotNumber = i + 1,
                Title = waitingText,
                IsActive = false
            };
        }
        return snapshot;
    }

    internal static ActiveDownloadSlot? ResolveSlot(ActiveDownloadSlot[] snapshot, int index) =>
        index >= 0 && index < snapshot.Length ? snapshot[index] : null;

    internal static (int ReconciledSuccessCount, List<(DownloadEntry Entry, string FilePath)> RecoveredEntries) ReconcileBatchResults(
        string folder,
        string formatType,
        IReadOnlyList<(DownloadEntry Entry, DownloadResult Result)> itemResults,
        DateTime batchStartedUtc)
    {
        var successCount = 0;
        var recovered = new List<(DownloadEntry Entry, string FilePath)>();
        var claimedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (entry, result) in itemResults)
        {
            if (result.Success)
            {
                successCount++;
                if (!string.IsNullOrWhiteSpace(result.FilePath))
                {
                    claimedPaths.Add(result.FilePath);
                }
            }
        }

        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return (successCount, recovered);
        }

        var expectedExt = "." + (string.IsNullOrWhiteSpace(formatType) ? "mp3" : formatType.Trim().TrimStart('.').ToLowerInvariant());
        var folderFiles = new List<string>();
        try
        {
            folderFiles = Directory.EnumerateFiles(folder)
                .Where(f => Path.GetExtension(f).Equals(expectedExt, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch
        {
            return (successCount, recovered);
        }

        foreach (var (entry, result) in itemResults)
        {
            if (result.Success) continue;

            var title = entry.Title;
            if (string.IsNullOrWhiteSpace(title)) continue;

            var candidates = BuildTitleCandidates(title);
            foreach (var file in folderFiles)
            {
                if (claimedPaths.Contains(file)) continue;
                var stem = Path.GetFileNameWithoutExtension(file);
                if (!candidates.Any(c => stem.Equals(c, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (DownloadEngine.IsActivePartFile(file + ".part", batchStartedUtc))
                {
                    continue;
                }

                try
                {
                    if (new FileInfo(file).Length <= 0) continue;
                }
                catch
                {
                    continue;
                }

                claimedPaths.Add(file);
                recovered.Add((entry, file));
                successCount++;
                break;
            }
        }

        return (successCount, recovered);
    }

    private static List<string> BuildTitleCandidates(string title)
    {
        var candidates = new List<string>();
        var sanitized = Helpers.SanitizeFilename(title);
        if (!string.IsNullOrWhiteSpace(sanitized))
        {
            candidates.Add(sanitized);
        }

        foreach (var pattern in Constants.TitleCleaningPatterns)
        {
            var cleaned = Helpers.SanitizeFilename(Regex.Replace(title, pattern, string.Empty, RegexOptions.IgnoreCase).Trim());
            if (!string.IsNullOrWhiteSpace(cleaned) && !candidates.Contains(cleaned, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(cleaned);
            }
        }

        return candidates;
    }

    private async Task StartBatchDownloadAsync(List<DownloadEntry> entries, string? playlistTitle = null,
        string? format = null, string? bitrate = null)
    {
        var cts = new CancellationTokenSource();
        _downloadCts = cts;
        SavePreferences();

        var useFormat = format ?? SelectedFormat;
        var useBitrate = bitrate ?? SelectedBitrate;
        var batchConcurrent = Math.Clamp(SelectedConcurrent, 1, 5);
        var batchBrowser = SelectedBrowser;
        var batchSponsorBlock = IsSponsorBlock;
        var batchNormalize = IsNormalize;
        var batchEmbedLyrics = IsEmbedLyrics;
        var batchEnumerate = IsEnumerate;
        var batchSearchSource = SelectedSearchSource;
        var batchProxy = ResolveProxy();
        var batchCookiesPath = ResolveCookiesPath();
        var batchTrimSilence = _config.Get("trim_silence", false);
        var batchLyricsFallback = _config.Get("lyrics_api_fallback", true);
        var batchDiagnosticVerbose = _config.Get("download_diagnostic_verbose", false);
        var batchStartedUtc = DateTime.UtcNow;
        var batchResults = new System.Collections.Concurrent.ConcurrentBag<(DownloadEntry Entry, DownloadResult Result)>();

        var batchTargetFolder = !string.IsNullOrWhiteSpace(playlistTitle)
            ? Path.Combine(DestinationFolder, Helpers.SanitizeFolderName(playlistTitle))
            : DestinationFolder;

        var total = entries.Count;
        var completed = 0;
        var successCount = 0;

        var loc = LocalizationService.Instance;
        CurrentPhase = DownloadTaskPhase.Downloading;
        StatusText = string.Format(loc["DownloadBatchStarting"], total, Path.GetFileName(batchTargetFolder));
        ProgressPercentage = 0;
        ProgressDetail = string.Format(loc["DownloadBatchProgressInit"], total);
        LastErrorTechnicalDetail = string.Empty;
        HasErrorDetails = false;
        LastDiagnosticFilePath = string.Empty;
        HasDiagnosticFile = false;
        LogService.Instance.Info($"Carpeta de destino para la lista: {batchTargetFolder}");

        var slotPool = new System.Collections.Concurrent.ConcurrentQueue<int>(Enumerable.Range(0, batchConcurrent));
        var slotsSnapshot = BuildSlotSnapshot(batchConcurrent);
        Application.Current?.Dispatcher.Invoke(() =>
        {
            ActiveSlots.Clear();
            foreach (var s in slotsSnapshot)
            {
                ActiveSlots.Add(s);
            }
            HasActiveBatchSlots = true;
        });

        try
        {
            Directory.CreateDirectory(batchTargetFolder);

            using var throttler = new SemaphoreSlim(batchConcurrent);
            var tasks = entries.Select((entry, idx) => Task.Run(async () =>
            {
                await throttler.WaitAsync(cts.Token);
                var hasSlot = slotPool.TryDequeue(out var slotIdx);
                var slot = hasSlot ? ResolveSlot(slotsSnapshot, slotIdx) : null;
                var itemIndex = idx + 1;
                var itemTitle = entry.Title ?? "Canción";
                long lastProgressTick = 0;

                try
                {
                    if (cts.Token.IsCancellationRequested) return;

                    if (slot != null)
                    {
                        _ = Application.Current?.Dispatcher.InvokeAsync(() =>
                        {
                            slot.Title = itemTitle;
                            slot.Progress = 0;
                            slot.Speed = "...";
                            slot.Eta = "...";
                            slot.IsActive = true;
                        });
                    }

                    _ = Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        StatusText = string.Format(loc["DownloadBatchItemDownloading"], itemIndex, total, itemTitle);
                    });

                    var query = entry.Url ?? entry.Title ?? "";
                    DownloadResult res;
                    try
                    {
                        res = DownloadEngine.DownloadItem(
                            query,
                            useFormat,
                            useBitrate,
                            outFolder: batchTargetFolder,
                            isSearch: !Helpers.IsUrl(query),
                            sponsorblock: batchSponsorBlock,
                            cookiesBrowser: batchBrowser,
                            proxy: batchProxy,
                            normalize: batchNormalize,
                            embedLyrics: batchEmbedLyrics,
                            cancelEvent: cts.Token,
                            trimSilence: batchTrimSilence,
                            lyricsApiFallback: batchLyricsFallback,
                            loggerCallback: msg => LogService.Instance.Info(msg),
                            cookiesPath: batchCookiesPath,
                            isEnumerate: batchEnumerate,
                            itemIndex: itemIndex,
                            searchSource: batchSearchSource,
                            diagnosticVerbose: batchDiagnosticVerbose,
                            progressCallback: dict =>
                            {
                                if (slot == null) return;
                                var now = Environment.TickCount64;
                                if (now - Interlocked.Read(ref lastProgressTick) < 200) return;
                                Interlocked.Exchange(ref lastProgressTick, now);

                                double pct = 0;
                                var hasPct = dict.TryGetValue("percent", out var pctStr) &&
                                    double.TryParse(pctStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out pct);
                                var hasSpd = dict.TryGetValue("speed", out var spd);
                                var hasEta = dict.TryGetValue("eta", out var eta);

                                _ = Application.Current?.Dispatcher.InvokeAsync(() =>
                                {
                                    if (hasPct) slot.Progress = pct;
                                    if (hasSpd && spd != null) slot.Speed = spd;
                                    if (hasEta && eta != null) slot.Eta = eta;
                                }, System.Windows.Threading.DispatcherPriority.Normal);
                            });
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception itemEx)
                    {
                        LogService.Instance.Error($"Error en ítem '{itemTitle}': {itemEx.Message}");
                        res = new DownloadResult { Success = false, ErrorMessage = itemEx.Message };
                    }

                    batchResults.Add((entry, res));
                    var done = Interlocked.Increment(ref completed);
                    if (res.Success)
                    {
                        Interlocked.Increment(ref successCount);
                        _historyManager.AddEntry(new DownloadEntry
                        {
                            Title = entry.Title ?? Path.GetFileNameWithoutExtension(res.FilePath),
                            Url = entry.Url ?? query,
                            Uploader = entry.Uploader,
                            Duration = entry.Duration,
                            FilePath = res.FilePath,
                            Format = useFormat,
                            Status = "OK",
                            Timestamp = DateTime.Now
                        });
                    }
                    else
                    {
                        if (!string.IsNullOrWhiteSpace(res.TechnicalDetail))
                        {
                            var detail = res.TechnicalDetail;
                            _ = Application.Current?.Dispatcher.InvokeAsync(() =>
                            {
                                LastErrorTechnicalDetail = detail;
                                HasErrorDetails = true;
                            });
                        }
                        if (!string.IsNullOrWhiteSpace(res.DiagnosticFilePath))
                        {
                            var diagPath = res.DiagnosticFilePath;
                            _ = Application.Current?.Dispatcher.InvokeAsync(() =>
                            {
                                LastDiagnosticFilePath = diagPath;
                                HasDiagnosticFile = File.Exists(diagPath);
                            });
                        }
                    }

                    var overallPct = Math.Round((double)done / total * 100, 1);
                    var itemOutcome = res.Success
                        ? loc["DownloadBatchItemOk"]
                        : string.Format(loc["DownloadBatchItemErr"], res.ErrorMessage ?? loc["DownloadErrorGeneric"]);
                    _ = Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        ProgressPercentage = overallPct;
                        ProgressDetail = string.Format(loc["DownloadBatchProgressDetail"], done, total, overallPct);
                        StatusText = string.Format(loc["DownloadBatchItemStatus"], done, total, itemOutcome, itemTitle);
                    });
                }
                finally
                {
                    if (slot != null)
                    {
                        _ = Application.Current?.Dispatcher.InvokeAsync(() =>
                        {
                            slot.IsActive = false;
                            slot.Title = LocalizationService.Instance.Get("BatchSlotWaiting", "En espera...");
                            slot.Progress = 0;
                            slot.Speed = string.Empty;
                            slot.Eta = string.Empty;
                        });
                    }

                    if (hasSlot)
                    {
                        slotPool.Enqueue(slotIdx);
                    }

                    throttler.Release();
                }
            }, cts.Token));

            try
            {
                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
            }

            if (cts.IsCancellationRequested)
            {
                CleanupFailedDownloadArtifacts(batchTargetFolder, title: null);
                CurrentPhase = DownloadTaskPhase.Idle;
                StatusText = string.Format(loc["DownloadBatchCanceledSummary"], successCount, total);
                ProgressDetail = string.Format(loc["DownloadBatchCanceledDetail"], successCount, total - successCount);
                return;
            }

            var allBatchResults = batchResults.ToList();
            var (reconciledSuccessCount, recoveredEntries) = ReconcileBatchResults(
                batchTargetFolder, useFormat, allBatchResults, batchStartedUtc);

            foreach (var (recEntry, recFilePath) in recoveredEntries)
            {
                LogService.Instance.Warn($"Reconciliación de lote: archivo válido recuperado para '{recEntry.Title}' en {recFilePath}");
                _historyManager.AddEntry(new DownloadEntry
                {
                    Title = recEntry.Title ?? Path.GetFileNameWithoutExtension(recFilePath),
                    Url = recEntry.Url ?? recEntry.Title ?? string.Empty,
                    Uploader = recEntry.Uploader,
                    Duration = recEntry.Duration,
                    FilePath = recFilePath,
                    Format = useFormat,
                    Status = "OK",
                    Timestamp = DateTime.Now
                });
            }

            var recoveredSet = new HashSet<DownloadEntry>(recoveredEntries.Select(r => r.Entry));
            foreach (var (entry, result) in allBatchResults)
            {
                if (!result.Success && !recoveredSet.Contains(entry))
                {
                    CleanupFailedDownloadArtifacts(batchTargetFolder, entry.Title, requirePrefix: true);
                }
            }

            successCount = reconciledSuccessCount;
            CurrentPhase = successCount == 0 && total > 0 ? DownloadTaskPhase.Error : DownloadTaskPhase.Completed;
            StatusText = string.Format(loc["DownloadBatchCompletedSummary"], successCount, total);
            ProgressPercentage = 100;
            ProgressDetail = string.Format(loc["DownloadBatchCompletedDetail"], successCount, total - successCount);

            NotificationService.Instance.NotifyBatchComplete(successCount, total);
        }
        catch (OperationCanceledException)
        {
            CurrentPhase = DownloadTaskPhase.Idle;
            StatusText = loc["DownloadBatchCanceledSimple"];
        }
        catch (Exception ex)
        {
            CurrentPhase = DownloadTaskPhase.Error;
            StatusText = string.Format(loc["DownloadBatchError"], ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_downloadCts, cts))
            {
                _downloadCts = null;
            }
            cts.Dispose();
            Application.Current?.Dispatcher.Invoke(() =>
            {
                HasActiveBatchSlots = false;
                ActiveSlots.Clear();
            });
        }
    }

    private static void CleanupFailedDownloadArtifacts(string folder, string? title, bool requirePrefix = false)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return;
        }

        List<string>? candidates = null;
        if (!string.IsNullOrWhiteSpace(title))
        {
            candidates = BuildTitleCandidates(title);
        }

        if (requirePrefix && (candidates == null || candidates.Count == 0))
        {
            return;
        }

        try
        {
            DownloadEngine.CleanupTempFiles(folder, candidates);
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn($"No se pudieron limpiar archivos temporales: {ex.Message}");
        }
    }

    internal static bool SafeCancel(CancellationTokenSource? cts)
    {
        if (cts == null) return false;

        try
        {
            if (!cts.IsCancellationRequested)
            {
                cts.Cancel();
                return true;
            }
        }
        catch (ObjectDisposedException)
        {
        }

        return false;
    }

    [RelayCommand]
    private void CancelDownload()
    {
        if (SafeCancel(_downloadCts))
        {
            StatusText = LocalizationService.Instance["DownloadStatusCanceling"];
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _clipboardMonitor.Dispose();
        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
    }
}

public partial class ActiveDownloadSlot : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplaySlot))]
    private int _slotNumber;

    [ObservableProperty]
    private string _title = LocalizationService.Instance.Get("BatchSlotWaiting", "En espera...");

    [ObservableProperty]
    private double _progress = 0;

    [ObservableProperty]
    private string _speed = string.Empty;

    [ObservableProperty]
    private string _eta = string.Empty;

    [ObservableProperty]
    private bool _isActive = false;

    public string DisplaySlot => string.Format(LocalizationService.Instance.Get("BatchSlotHeaderFormat", "Hilo {0}:"), SlotNumber);
}
