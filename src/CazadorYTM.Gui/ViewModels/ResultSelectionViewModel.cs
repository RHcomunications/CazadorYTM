namespace CazadorYTM.Gui.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CazadorYTM.Core;
using CazadorYTM.Core.Models;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.Services;

public partial class SelectableTrackViewModel : ObservableObject
{
    public DownloadEntry Entry { get; }
    public int Index { get; }
    public int Total { get; }

    [ObservableProperty]
    private bool _isSelected;

    public string Title => Entry.Title ?? LocalizationService.Instance["SelectUntitledTrack"];
    public string Uploader => string.IsNullOrWhiteSpace(Entry.Uploader) ? LocalizationService.Instance["SelectUnknownArtist"] : Entry.Uploader;
    public string DurationFormatted => Entry.Duration.HasValue ? Helpers.FormatDuration(Entry.Duration.Value) : "--:--";
    public string DisplayText => $"{string.Format(LocalizationService.Instance["SelectTrackCounter"], Index, Total)} {Title} [{DurationFormatted}] ({Uploader})";
    public string? VideoId { get; }

    public SelectableTrackViewModel(DownloadEntry entry, int index, int total, bool initialSelected = false)
    {
        Entry = entry;
        Index = index;
        Total = total;
        _isSelected = initialSelected;
        VideoId = RadarActionService.GetVideoId(entry);
    }

    public override string ToString() => DisplayText;
}

public partial class ResultSelectionViewModel : ObservableObject, IDisposable
{
    private RadarActionService _radar = new();
    private bool _suppressCountUpdate;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private string _typeDescription;

    [ObservableProperty]
    private string _selectedCountText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LikeTrackCommand))]
    [NotifyCanExecuteChangedFor(nameof(DislikeTrackCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearTrackRatingCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddTrackToPlaylistCommand))]
    private SelectableTrackViewModel? _selectedTrack;

    public ObservableCollection<SelectableTrackViewModel> Tracks { get; } = new();

    public event Action<bool>? RequestClose;

    public ResultSelectionViewModel(string title, string typeDescription, List<DownloadEntry> entries)
    {
        _title = string.Format(LocalizationService.Instance["SelectTitleCount"], title, entries.Count);
        _typeDescription = typeDescription;

        var total = entries.Count;
        for (var i = 0; i < total; i++)
        {
            var item = new SelectableTrackViewModel(entries[i], i + 1, total, initialSelected: false);
            item.PropertyChanged += (s, e) =>
            {
                if (!_suppressCountUpdate && e.PropertyName == nameof(SelectableTrackViewModel.IsSelected))
                {
                    UpdateSelectedCount();
                }
            };
            Tracks.Add(item);
        }

        if (Tracks.Count > 0)
        {
            SelectedTrack = Tracks[0];
        }

        UpdateSelectedCount();
    }

    private void UpdateSelectedCount()
    {
        var selected = Tracks.Count(t => t.IsSelected);
        SelectedCountText = string.Format(LocalizationService.Instance["SelectSelectedCount"], selected, Tracks.Count);
    }

    public bool CanUseRadarActions => _radar.IsSessionConnected;

    [RelayCommand]
    private void CopyUrl(SelectableTrackViewModel? track = null)
    {
        var target = track ?? SelectedTrack ?? Tracks.FirstOrDefault();
        if (target == null) return;

        var url = !string.IsNullOrWhiteSpace(target.Entry.Url)
            ? target.Entry.Url
            : (!string.IsNullOrWhiteSpace(target.VideoId) ? $"https://youtu.be/{target.VideoId}" : null);

        if (!string.IsNullOrWhiteSpace(url))
        {
            try
            {
                Clipboard.SetText(url);
                DialogService.Instance.ShowMessage(
                    LocalizationService.Instance["HistoryMsgLinkCopied"],
                    LocalizationService.Instance["TitleInfo"],
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                LogService.Instance.Warn($"No se pudo copiar al portapapeles: {ex.Message}");
                DialogService.Instance.ShowMessage(
                    string.Format(LocalizationService.Instance["CookiesClipboardError"], ex.Message),
                    LocalizationService.Instance["TitleError"],
                    MessageBoxImage.Error);
            }
        }
    }

    [RelayCommand]
    private void OpenCookiesManager()
    {
        var win = new Views.CookiesManagerWindow
        {
            Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
                    ?? Application.Current?.MainWindow
        };
        win.ShowDialog();
        _radar = new RadarActionService();
        OnPropertyChanged(nameof(CanUseRadarActions));
        LikeTrackCommand.NotifyCanExecuteChanged();
        DislikeTrackCommand.NotifyCanExecuteChanged();
        ClearTrackRatingCommand.NotifyCanExecuteChanged();
        AddTrackToPlaylistCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanActOnTrack))]
    private async Task LikeTrack(SelectableTrackViewModel? track) =>
        await ApplyRatingAsync(track, RadarRating.Like);

    [RelayCommand(CanExecute = nameof(CanActOnTrack))]
    private async Task DislikeTrack(SelectableTrackViewModel? track) =>
        await ApplyRatingAsync(track, RadarRating.Dislike);

    [RelayCommand(CanExecute = nameof(CanActOnTrack))]
    private async Task ClearTrackRating(SelectableTrackViewModel? track) =>
        await ApplyRatingAsync(track, RadarRating.None);

    [RelayCommand(CanExecute = nameof(CanActOnTrack))]
    private async Task AddTrackToPlaylist(SelectableTrackViewModel? track)
    {
        if (track?.VideoId is not { } videoId)
        {
            return;
        }

        var loc = LocalizationService.Instance;

        try
        {
            var status = await _radar.AddToPlaylistAsync(videoId, track.Title);
            if (status != null)
            {
                NotificationService.Instance.Notify("Radar YTM", status, NotificationType.Success);
            }
        }
        catch (Exception ex)
        {
            var err = Format(loc["RadarErrorAddToPlaylist"], ex.Message);
            NotificationService.Instance.NotifyError("Radar YTM", err);
            LogService.Instance.Error($"Error al añadir a lista desde resultados: {ex.Message}");
        }
    }

    private bool CanActOnTrack(SelectableTrackViewModel? track) =>
        CanUseRadarActions && track?.VideoId != null;

    private async Task ApplyRatingAsync(SelectableTrackViewModel? track, RadarRating rating)
    {
        if (track?.VideoId is not { } videoId)
        {
            return;
        }

        var loc = LocalizationService.Instance;

        try
        {
            var status = await _radar.SetRatingAsync(videoId, track.Title, rating);
            if (status != null)
            {
                NotificationService.Instance.Notify("Radar YTM", status, NotificationType.Success);
            }
        }
        catch (Exception ex)
        {
            var err = Format(loc["RadarErrorRating"], ex.Message);
            NotificationService.Instance.NotifyError("Radar YTM", err);
            LogService.Instance.Error($"Error al valorar pista desde resultados: {ex.Message}");
        }
    }

    private static string Format(string template, params string[] values) =>
        Helpers.FormatTemplate(template, values);

    [RelayCommand]
    private void SelectAll()
    {
        _suppressCountUpdate = true;
        try
        {
            foreach (var track in Tracks)
            {
                track.IsSelected = true;
            }
        }
        finally
        {
            _suppressCountUpdate = false;
        }
        UpdateSelectedCount();
    }

    [RelayCommand]
    private void DeselectAll()
    {
        _suppressCountUpdate = true;
        try
        {
            foreach (var track in Tracks)
            {
                track.IsSelected = false;
            }
        }
        finally
        {
            _suppressCountUpdate = false;
        }
        UpdateSelectedCount();
    }

    [RelayCommand]
    private void ExportTxt()
    {
        var selected = Tracks.Where(t => t.IsSelected).Select(t => t.Entry.Url ?? t.Entry.Title ?? "").ToList();
        if (selected.Count == 0)
        {
            DialogService.Instance.ShowMessage(LocalizationService.Instance["SelectMsgNothingToExport"], LocalizationService.Instance["TitleWarning"], MessageBoxImage.Warning);
            return;
        }

        var path = DialogService.Instance.SaveFile("pistas_seleccionadas.txt", LocalizationService.Instance["SelectTextFilesFilter"]);
        if (!string.IsNullOrEmpty(path))
        {
            try
            {
                File.WriteAllLines(path, selected);
                DialogService.Instance.ShowMessage(string.Format(LocalizationService.Instance["SelectMsgExportDone"], selected.Count), LocalizationService.Instance["TitleSuccess"], MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                DialogService.Instance.ShowMessage(string.Format(LocalizationService.Instance["CommonMsgExportFailed"], ex.Message), LocalizationService.Instance["TitleError"], MessageBoxImage.Error);
            }
        }
    }

    [RelayCommand]
    private void Confirm()
    {
        var selectedCount = Tracks.Count(t => t.IsSelected);
        if (selectedCount == 0)
        {
            DialogService.Instance.ShowMessage(LocalizationService.Instance["SelectMsgPickToDownload"], LocalizationService.Instance["TitleWarning"], MessageBoxImage.Warning);
            return;
        }

        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        RequestClose?.Invoke(false);
    }

    public void Dispose()
    {
    }

    public List<DownloadEntry> GetSelectedEntries()
    {
        return Tracks.Where(t => t.IsSelected).Select(t => t.Entry).ToList();
    }
}
