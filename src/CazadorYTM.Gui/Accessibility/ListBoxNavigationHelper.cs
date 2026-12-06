namespace CazadorYTM.Gui.Accessibility;

using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

/// <summary>
/// Shared keyboard-navigation and deterministic item-focus helper for virtualized ListBox views.
/// </summary>
public static class ListBoxNavigationHelper
{
    /// <summary>
    /// Hook opcional para pruebas deterministas de teclado sin depender del estado físico global de <see cref="Keyboard.Modifiers"/>.
    /// </summary>
    public static Func<ModifierKeys>? ModifiersOverride { get; set; }

    public static ModifierKeys GetEffectiveModifiers(KeyEventArgs? e = null) =>
        ModifiersOverride?.Invoke() ?? e?.KeyboardDevice?.Modifiers ?? Keyboard.Modifiers;

    public static void FocusListAndItem(ListBox listBox, object? item = null, Action? fallbackWhenHidden = null)
    {
        listBox.Dispatcher.InvokeAsync(() =>
        {
            if (!listBox.IsVisible)
            {
                fallbackWhenHidden?.Invoke();
                return;
            }

            var target = item ?? listBox.SelectedItem ?? (listBox.Items.Count > 0 ? listBox.Items[0] : null);
            if (target == null)
            {
                listBox.Focus();
                return;
            }

            var index = listBox.Items.IndexOf(target);
            if (index < 0) index = 0;

            listBox.SelectedIndex = index;
            FocusItemContainer(listBox, index);
        }, DispatcherPriority.Loaded);
    }

    public static void FocusItemContainer(ListBox listBox, int index)
    {
        if (index < 0 || index >= listBox.Items.Count) return;

        var item = listBox.Items[index];
        listBox.ScrollIntoView(item);

        if (listBox.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem lbi)
        {
            lbi.Focus();
            Keyboard.Focus(lbi);
        }
        else
        {
            listBox.Dispatcher.InvokeAsync(() =>
            {
                if (index < listBox.Items.Count &&
                    listBox.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem retryLbi)
                {
                    retryLbi.Focus();
                    Keyboard.Focus(retryLbi);
                }
                else
                {
                    listBox.Focus();
                }
            }, DispatcherPriority.Loaded);
        }
    }

    public static void SyncSelectionFocus(ListBox listBox)
    {
        if (listBox.SelectedIndex >= 0 && listBox.IsKeyboardFocusWithin)
        {
            FocusItemContainer(listBox, listBox.SelectedIndex);
        }
    }

    public static bool HandleUpDownKey(ListBox listBox, KeyEventArgs e)
    {
        var modifiers = GetEffectiveModifiers(e);
        var hasNavigationModifier =
            (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift)) != 0;

        if (hasNavigationModifier || e.Key is not (Key.Up or Key.Down))
        {
            return false;
        }

        e.Handled = true;
        var count = listBox.Items.Count;
        if (count == 0) return true;

        var curIdx = listBox.SelectedIndex;
        if (curIdx < 0)
        {
            listBox.SelectedIndex = 0;
            FocusItemContainer(listBox, 0);
            return true;
        }

        if (e.Key == Key.Up)
        {
            var nextIdx = curIdx == 0 ? 0 : curIdx - 1;
            if (nextIdx != curIdx) listBox.SelectedIndex = nextIdx;
            FocusItemContainer(listBox, nextIdx);
            return true;
        }

        var downIdx = curIdx >= count - 1 ? count - 1 : curIdx + 1;
        if (downIdx != curIdx) listBox.SelectedIndex = downIdx;
        FocusItemContainer(listBox, downIdx);
        return true;
    }

    public static void FocusFirstEnabledMenuItem(ContextMenu? menu)
    {
        if (menu == null) return;

        menu.Dispatcher.InvokeAsync(() =>
        {
            if (!menu.IsOpen) return;
            foreach (var item in menu.Items)
            {
                if (item is MenuItem mi && mi.IsEnabled)
                {
                    mi.Focus();
                    Keyboard.Focus(mi);
                    return;
                }
            }
            menu.Focus();
        }, DispatcherPriority.Input);
    }

    /// <summary>
    /// Cambia circularmente a la pestaña siguiente o anterior de un <see cref="TabControl"/>
    /// (Ctrl+Tab / Ctrl+Shift+Tab), enfocando la nueva cabecera y notificando a UIA/NVDA.
    /// </summary>
    public static bool CycleTabControl(TabControl tabControl, bool backwards)
    {
        var count = tabControl.Items.Count;
        if (count <= 1)
        {
            return false;
        }

        var current = tabControl.SelectedIndex;
        var next = current < 0
            ? 0
            : backwards
                ? (current - 1 + count) % count
                : (current + 1) % count;

        tabControl.SelectedIndex = next;

        var tabItem = tabControl.SelectedItem as TabItem
                      ?? tabControl.ItemContainerGenerator.ContainerFromIndex(next) as TabItem;
        if (tabItem != null)
        {
            tabItem.Focus();
            Keyboard.Focus(tabItem);
            var peer = UIElementAutomationPeer.FromElement(tabItem)
                       ?? UIElementAutomationPeer.CreatePeerForElement(tabItem);
            peer?.RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
        }

        return true;
    }
}
