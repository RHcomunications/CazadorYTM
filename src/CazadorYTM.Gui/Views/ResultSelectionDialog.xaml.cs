namespace CazadorYTM.Gui.Views;

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CazadorYTM.Gui.ViewModels;

public partial class ResultSelectionDialog : Window
{
    public ResultSelectionDialog()
    {
        InitializeComponent();
        Services.Win11ThemeHelper.ApplyWin11Backdrop(this, isDialog: true);
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Closed += (s, e) => (DataContext as ResultSelectionViewModel)?.Dispose();
        PreviewKeyDown += OnWindowPreviewKeyDown;
        PreviewKeyUp += OnWindowPreviewKeyUp;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (TracksList.Items.Count > 0)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (TracksList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem container)
                {
                    var cb = FindVisualChild<CheckBox>(container);
                    cb?.Focus();
                }
                else
                {
                    TracksList.Focus();
                }
            }, DispatcherPriority.Input);
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typedChild)
                return typedChild;

            var descendant = FindVisualChild<T>(child);
            if (descendant != null)
                return descendant;
        }
        return null;
    }

    public static bool IsAppsKey(Key key, Key systemKey) =>
        key == Key.Apps || systemKey == Key.Apps;

    public static bool IsShiftF10Shortcut(Key key, Key systemKey, ModifierKeys modifiers) =>
        (key == Key.F10 || systemKey == Key.F10) && (modifiers & ModifierKeys.Shift) != 0;

    public static bool IsContextMenuShortcut(Key key, Key systemKey, ModifierKeys modifiers)
    {
        return IsShiftF10Shortcut(key, systemKey, modifiers) || IsAppsKey(key, systemKey);
    }

    public static bool ShouldHandleContextMenuKeyUp(Key key, Key systemKey, bool isTracksListFocused, bool isMenuOpen)
    {
        return IsAppsKey(key, systemKey) && (isTracksListFocused || isMenuOpen);
    }

    public static bool ShouldOpenContextMenuOnKeyDown(Key key, Key systemKey, ModifierKeys modifiers, bool isRepeat)
    {
        return !isRepeat && IsShiftF10Shortcut(key, systemKey, modifiers);
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (IsContextMenuShortcut(e.Key, e.SystemKey, Keyboard.Modifiers) &&
            TracksList.IsKeyboardFocusWithin)
        {
            if (ShouldOpenContextMenuOnKeyDown(e.Key, e.SystemKey, Keyboard.Modifiers, e.IsRepeat))
            {
                TryOpenTrackContextMenuIfClosed();
            }

            e.Handled = true;
            return;
        }

        if (TracksList.ContextMenu?.IsOpen == true || Keyboard.FocusedElement is MenuItem)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (Keyboard.FocusedElement is not Button && DataContext is ResultSelectionViewModel vm)
            {
                vm.ConfirmCommand.Execute(null);
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Escape)
        {
            if (DataContext is ResultSelectionViewModel vm)
            {
                vm.CancelCommand.Execute(null);
                e.Handled = true;
            }
        }
    }

    private void OnWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (ShouldHandleContextMenuKeyUp(
                e.Key,
                e.SystemKey,
                TracksList.IsKeyboardFocusWithin,
                TracksList.ContextMenu?.IsOpen == true))
        {
            e.Handled = true;
            if (TracksList.IsKeyboardFocusWithin)
            {
                TryOpenTrackContextMenuIfClosed();
            }
        }
    }

    private void TracksList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        TryOpenTrackContextMenuIfClosed(e.OriginalSource as DependencyObject);
    }

    public bool TryOpenTrackContextMenuIfClosed(DependencyObject? source = null)
    {
        if (TracksList.ContextMenu?.IsOpen == true)
        {
            return false;
        }

        OpenTrackContextMenu(source);
        return true;
    }

    public void OpenTrackContextMenu(DependencyObject? source = null)
    {
        var targetElement = source ?? Keyboard.FocusedElement as DependencyObject;
        if (targetElement != null &&
            ItemsControl.ContainerFromElement(TracksList, targetElement) is ListBoxItem container)
        {
            TracksList.SelectedItem = container.DataContext;
        }

        var menu = TracksList.ContextMenu;
        if (menu == null)
        {
            return;
        }

        menu.PlacementTarget = TracksList;
        menu.DataContext = DataContext;
        menu.IsOpen = true;

        Dispatcher.InvokeAsync(() =>
        {
            if (!menu.IsOpen) return;
            foreach (var item in menu.Items)
            {
                if (item is MenuItem mi && mi.IsEnabled)
                {
                    mi.Focus();
                    return;
                }
            }
            menu.Focus();
        }, DispatcherPriority.Input);
    }

    private void TracksList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBox list || e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        if (ItemsControl.ContainerFromElement(list, source) is ListBoxItem container)
        {
            list.SelectedItem = container.DataContext;
        }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is ResultSelectionViewModel oldVm)
        {
            oldVm.RequestClose -= HandleRequestClose;
        }
        if (e.NewValue is ResultSelectionViewModel newVm)
        {
            newVm.RequestClose += HandleRequestClose;
        }
    }

    private void HandleRequestClose(bool result)
    {
        DialogResult = result;
    }
}
