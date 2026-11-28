namespace CazadorYTM.Gui.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using CazadorYTM.Core.Models;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.Views;
using CazadorYTM.Gui.ViewModels;

public sealed record PlaylistSelection(string? PlaylistId, string? NewPlaylistTitle);

public sealed record DownloadFormatChoice(bool UseDefault, string Format, string Bitrate);

public class DialogService
{
    private static readonly Lazy<DialogService> _instance = new(() => new DialogService());
    public static DialogService Instance => _instance.Value;

    public Action<string, string, MessageBoxImage>? MessageHandler { get; set; }
    public Func<string, string?, bool>? ConfirmationHandler { get; set; }

    public string? SelectFolder(string? initialDirectory = null, string? title = null)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title ?? LocalizationService.Instance["DialogSelectFolderTitle"],
            InitialDirectory = !string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory)
                ? initialDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)
        };

        if (dialog.ShowDialog() == true)
        {
            return dialog.FolderName;
        }
        return null;
    }

    public string? SelectFile(string filter, string? initialDirectory = null, string? title = null)
    {
        var dialog = new OpenFileDialog
        {
            Title = title ?? LocalizationService.Instance["DialogSelectFileTitle"],
            Filter = filter,
            InitialDirectory = !string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory)
                ? initialDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };

        if (dialog.ShowDialog() == true)
        {
            return dialog.FileName;
        }
        return null;
    }

    public string? SaveFile(string defaultFileName, string filter, string? title = null)
    {
        var dialog = new SaveFileDialog
        {
            Title = title ?? LocalizationService.Instance["DialogSaveFileTitle"],
            FileName = defaultFileName,
            Filter = filter
        };

        if (dialog.ShowDialog() == true)
        {
            return dialog.FileName;
        }
        return null;
    }

    private static Window? GetActiveOwner() =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
        ?? Application.Current?.MainWindow;

    public void ShowMessage(string message, string title = "Cazador YTM", MessageBoxImage icon = MessageBoxImage.Information)
    {
        if (MessageHandler != null)
        {
            MessageHandler(message, title, icon);
            return;
        }

        void Display()
        {
            var owner = GetActiveOwner();
            if (owner != null && owner.IsVisible)
            {
                MessageBox.Show(owner, message, title, MessageBoxButton.OK, icon);
            }
            else
            {
                MessageBox.Show(message, title, MessageBoxButton.OK, icon);
            }
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(Display);
        }
        else
        {
            Display();
        }
    }

    public bool ShowConfirmation(string message, string? title = null)
    {
        if (ConfirmationHandler != null)
        {
            return ConfirmationHandler(message, title);
        }

        bool Display()
        {
            var owner = GetActiveOwner();
            var confirmTitle = title ?? LocalizationService.Instance["ConfirmTitle"];
            if (owner != null && owner.IsVisible)
            {
                return MessageBox.Show(owner, message, confirmTitle, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            }
            return MessageBox.Show(message, confirmTitle, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            return dispatcher.Invoke(Display);
        }

        return Display();
    }

    public List<DownloadEntry>? ShowTrackSelectionDialog(string title, string typeDescription, List<DownloadEntry> tracks)
    {
        var vm = new ResultSelectionViewModel(title, typeDescription, tracks);
        var dialog = new ResultSelectionDialog
        {
            DataContext = vm,
            Owner = GetActiveOwner()
        };

        if (dialog.ShowDialog() == true)
        {
            return vm.GetSelectedEntries();
        }
        return null;
    }

    public PlaylistSelection? ShowPlaylistPicker(string trackTitle, IReadOnlyList<RadarItem> playlists)
    {
        var dialog = new PlaylistPickerWindow(trackTitle, playlists)
        {
            Owner = GetActiveOwner()
        };

        return dialog.ShowDialog() == true ? dialog.Selection : null;
    }

    public DownloadFormatChoice? ShowDownloadFormatDialog(string trackTitle, string defaultFormat, string defaultBitrate)
    {
        var dialog = new DownloadFormatDialog(trackTitle, defaultFormat, defaultBitrate)
        {
            Owner = GetActiveOwner()
        };

        return dialog.ShowDialog() == true ? dialog.Choice : null;
    }
}
