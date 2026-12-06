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
            Dispatcher.InvokeAsync(() => FocusTrackCheckBoxAt(0), DispatcherPriority.Input);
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
        var modifiers = Accessibility.ListBoxNavigationHelper.GetEffectiveModifiers(e);
        if (IsContextMenuShortcut(e.Key, e.SystemKey, modifiers) &&
            TracksList.IsKeyboardFocusWithin)
        {
            if (ShouldOpenContextMenuOnKeyDown(e.Key, e.SystemKey, modifiers, e.IsRepeat))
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
        menu.Closed -= OnTrackContextMenuClosed;
        menu.Closed += OnTrackContextMenuClosed;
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

    private void OnTrackContextMenuClosed(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            menu.Closed -= OnTrackContextMenuClosed;
        }

        if (!IsLoaded || TracksList.Items.Count == 0)
        {
            return;
        }

        var targetIndex = TracksList.SelectedIndex >= 0 ? TracksList.SelectedIndex : 0;
        Dispatcher.InvokeAsync(() =>
        {
            if (IsLoaded && (Keyboard.FocusedElement == null || Keyboard.FocusedElement is MenuItem || ReferenceEquals(Keyboard.FocusedElement, this)))
            {
                FocusTrackCheckBoxAt(targetIndex);
            }
        }, DispatcherPriority.Input);
    }

    private void TracksList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var modifiers = Accessibility.ListBoxNavigationHelper.GetEffectiveModifiers(e);
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift)) != 0 ||
            e.Key is not (Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown))
        {
            return;
        }

        if (TracksList.Items.Count == 0)
        {
            return;
        }

        e.Handled = true;
        var currentIndex = TracksList.SelectedIndex;
        if (Keyboard.FocusedElement is DependencyObject focused &&
            ItemsControl.ContainerFromElement(TracksList, focused) is ListBoxItem focusedContainer)
        {
            var idx = TracksList.ItemContainerGenerator.IndexFromContainer(focusedContainer);
            if (idx >= 0) currentIndex = idx;
        }

        var count = TracksList.Items.Count;
        const int pageStep = 10;
        var nextIndex = e.Key switch
        {
            Key.Up => Math.Max(0, currentIndex < 0 ? 0 : currentIndex - 1),
            Key.Down => Math.Min(count - 1, currentIndex < 0 ? 0 : currentIndex + 1),
            Key.Home => 0,
            Key.End => count - 1,
            Key.PageUp => Math.Max(0, (currentIndex < 0 ? 0 : currentIndex) - pageStep),
            Key.PageDown => Math.Min(count - 1, (currentIndex < 0 ? 0 : currentIndex) + pageStep),
            _ => Math.Max(0, currentIndex)
        };

        FocusTrackCheckBoxAt(nextIndex);
    }

    public void FocusTrackCheckBoxAt(int index)
    {
        if (index < 0 || index >= TracksList.Items.Count) return;

        TracksList.SelectedIndex = index;
        var item = TracksList.Items[index];
        TracksList.ScrollIntoView(item);

        if (TracksList.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem container)
        {
            var cb = FindVisualChild<CheckBox>(container);
            if (cb != null)
            {
                cb.Focus();
                Keyboard.Focus(cb);
                return;
            }
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (index < TracksList.Items.Count &&
                TracksList.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem retryContainer)
            {
                var cb = FindVisualChild<CheckBox>(retryContainer);
                if (cb != null)
                {
                    cb.Focus();
                    Keyboard.Focus(cb);
                }
            }
        }, DispatcherPriority.Loaded);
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
