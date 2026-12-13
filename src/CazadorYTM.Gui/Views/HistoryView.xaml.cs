namespace CazadorYTM.Gui.Views;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CazadorYTM.Core.Models;
using CazadorYTM.Gui.Accessibility;
using CazadorYTM.Gui.ViewModels;

public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();
    }

    public void FocusListAndItem(DownloadEntry? entry = null) =>
        ListBoxNavigationHelper.FocusListAndItem(ListHistory, entry);

    private void TxtSearchHistory_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Enter)
        {
            e.Handled = true;
            if (DataContext is HistoryViewModel vm)
            {
                vm.FlushPendingFilter();
            }
            FocusListAndItem(null);
        }
    }

    private void ListHistory_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is HistoryViewModel vm && ListHistory.SelectedItem is DownloadEntry entry && !ReferenceEquals(vm.SelectedEntry, entry))
        {
            vm.SelectedEntry = entry;
        }

        ListBoxNavigationHelper.SyncSelectionFocus(ListHistory);
    }

    private void ListHistory_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not HistoryViewModel vm) return;

        if (ListBoxNavigationHelper.HandleUpDownKey(ListHistory, e)) return;

        var modifiers = ListBoxNavigationHelper.GetEffectiveModifiers(e);
        var hasNavigationModifier =
            (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift)) != 0;

        if (!hasNavigationModifier && (e.Key is Key.Left or Key.Right))
        {
            // Evitar que las flechas horizontales saquen el foco de la fila hacia las pestañas superiores
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter || e.Key == Key.Return)
        {
            var target = ListHistory.SelectedItem as DownloadEntry ?? vm.SelectedEntry;
            if (target != null && vm.PlaySelectedCommand.CanExecute(target))
            {
                vm.PlaySelectedCommand.Execute(target);
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Delete)
        {
            var target = ListHistory.SelectedItem as DownloadEntry ?? vm.SelectedEntry;
            if (target != null)
            {
                vm.DeleteSelected(target);
                e.Handled = true;
                Dispatcher.InvokeAsync(() =>
                {
                    if (!IsLoaded) return;
                    if (ListHistory.Items.Count > 0)
                    {
                        FocusListAndItem(ListHistory.SelectedItem as DownloadEntry);
                    }
                    else
                    {
                        TxtSearchHistory.Focus();
                    }
                }, System.Windows.Threading.DispatcherPriority.Input);
            }
        }
        else if (e.Key == Key.F5)
        {
            vm.RefreshHistory();
            e.Handled = true;
        }
    }

    private void HistoryContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            ListBoxNavigationHelper.FocusFirstEnabledMenuItem(menu);
        }
    }

    private void HistoryContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            var focused = Keyboard.FocusedElement;
            if (focused == null || focused is MenuItem || focused is ContextMenu || focused is Window || ReferenceEquals(focused, ListHistory))
            {
                if (ListHistory.Items.Count > 0)
                {
                    FocusListAndItem(ListHistory.SelectedItem as DownloadEntry);
                }
                else
                {
                    TxtSearchHistory.Focus();
                }
            }
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ListHistory_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(ListHistory, source) is not ListBoxItem)
        {
            return;
        }

        if (DataContext is HistoryViewModel vm)
        {
            var target = ListHistory.SelectedItem as DownloadEntry ?? vm.SelectedEntry;
            if (target != null && vm.PlaySelectedCommand.CanExecute(target))
            {
                vm.PlaySelectedCommand.Execute(target);
                e.Handled = true;
            }
        }
    }
}
