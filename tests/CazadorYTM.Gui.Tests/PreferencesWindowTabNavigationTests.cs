namespace CazadorYTM.Gui.Tests;

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CazadorYTM.Gui.Views;
using Xunit;

[Collection("WPF")]
public class PreferencesWindowTabNavigationTests
{
    [Fact]
    public void PreferencesWindow_ScrollViewersInTabs_AreNotFocusableStops()
    {
        WpfTestHost.Run(() =>
        {
            var window = new PreferencesWindow();
            try
            {
                var prefTabs = Assert.IsType<TabControl>(window.FindName("PrefTabs"));
                for (var i = 0; i < 3; i++)
                {
                    var tabItem = Assert.IsType<TabItem>(prefTabs.Items[i]);
                    var sv = Assert.IsType<ScrollViewer>(tabItem.Content);
                    Assert.False(sv.Focusable, $"Tab {i} ScrollViewer should not be a Tab stop.");
                }
            }
            finally
            {
                (window.DataContext as IDisposable)?.Dispose();
            }
        });
    }

    [Fact]
    public void PreferencesWindow_FullTabAndShiftTabOrder_CyclesTabsContentSaveCancel()
    {
        WpfTestHost.Run(() =>
        {
            var window = new PreferencesWindow();
            try
            {
                var prefTabs = Assert.IsType<TabControl>(window.FindName("PrefTabs"));
                var btnSave = Assert.IsType<Button>(window.FindName("BtnSave"));
                var btnCancel = Assert.IsType<Button>(window.FindName("BtnCancel"));

                for (var i = 0; i < prefTabs.Items.Count; i++)
                {
                    prefTabs.SelectedIndex = i;
                    window.Measure(new Size(680, 620));
                    window.Arrange(new Rect(0, 0, 680, 620));
                    window.UpdateLayout();

                    var activeTab = Assert.IsType<TabItem>(prefTabs.SelectedItem);
                    var controls = window.GetTabStopControlsInSelectedTab();
                    Assert.NotEmpty(controls);

                    // Forward Tab: TabItem -> First control -> ... -> Last control -> BtnSave -> BtnCancel -> TabItem
                    Assert.Same(controls[0], window.ComputeNextTabTarget(activeTab, ModifierKeys.None));
                    Assert.Same(btnSave, window.ComputeNextTabTarget(controls[^1], ModifierKeys.None));
                    Assert.Same(btnCancel, window.ComputeNextTabTarget(btnSave, ModifierKeys.None));
                    Assert.Same(activeTab, window.ComputeNextTabTarget(btnCancel, ModifierKeys.None));

                    // Backward Shift+Tab: TabItem -> BtnCancel -> BtnSave -> Last control -> ... -> First control -> TabItem
                    Assert.Same(btnCancel, window.ComputeNextTabTarget(activeTab, ModifierKeys.Shift));
                    Assert.Same(btnSave, window.ComputeNextTabTarget(btnCancel, ModifierKeys.Shift));
                    Assert.Same(controls[^1], window.ComputeNextTabTarget(btnSave, ModifierKeys.Shift));
                    Assert.Same(activeTab, window.ComputeNextTabTarget(controls[0], ModifierKeys.Shift));

                    // Ctrl+Tab must NOT be treated as plain Tab
                    Assert.Null(window.ComputeNextTabTarget(activeTab, ModifierKeys.Control));
                    Assert.Null(window.ComputeNextTabTarget(activeTab, ModifierKeys.Control | ModifierKeys.Shift));
                }
            }
            finally
            {
                (window.DataContext as IDisposable)?.Dispose();
            }
        });
    }

    [Fact]
    public void CtrlTab_And_CtrlShiftTab_CycleTabsCircularly_InPreferencesCookiesAndMainWindow()
    {
        WpfTestHost.Run(() =>
        {
            var previousOverride = CazadorYTM.Gui.Accessibility.ListBoxNavigationHelper.ModifiersOverride;
            try
            {
                // 1. PreferencesWindow (4 tabs)
                var prefWindow = new PreferencesWindow();
                try
                {
                    var prefTabs = Assert.IsType<TabControl>(prefWindow.FindName("PrefTabs"));
                    prefTabs.SelectedIndex = 0;

                    SendTabKey(prefWindow, ModifierKeys.Control);
                    Assert.Equal(1, prefTabs.SelectedIndex);
                    SendTabKey(prefWindow, ModifierKeys.Control);
                    Assert.Equal(2, prefTabs.SelectedIndex);
                    SendTabKey(prefWindow, ModifierKeys.Control);
                    Assert.Equal(3, prefTabs.SelectedIndex);
                    SendTabKey(prefWindow, ModifierKeys.Control);
                    Assert.Equal(0, prefTabs.SelectedIndex);

                    SendTabKey(prefWindow, ModifierKeys.Control | ModifierKeys.Shift);
                    Assert.Equal(3, prefTabs.SelectedIndex);
                }
                finally
                {
                    (prefWindow.DataContext as IDisposable)?.Dispose();
                }

                // 2. CookiesManagerWindow (3 tabs)
                var cookiesWindow = new CookiesManagerWindow();
                var cookiesTabs = Assert.IsType<TabControl>(cookiesWindow.FindName("CookiesTabs"));
                cookiesTabs.SelectedIndex = 0;

                SendTabKey(cookiesWindow, ModifierKeys.Control);
                Assert.Equal(1, cookiesTabs.SelectedIndex);
                SendTabKey(cookiesWindow, ModifierKeys.Control);
                Assert.Equal(2, cookiesTabs.SelectedIndex);
                SendTabKey(cookiesWindow, ModifierKeys.Control);
                Assert.Equal(0, cookiesTabs.SelectedIndex);
                SendTabKey(cookiesWindow, ModifierKeys.Control | ModifierKeys.Shift);
                Assert.Equal(2, cookiesTabs.SelectedIndex);

                // 3. MainWindow (multiple open tabs)
                var tempCfg = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cazador_pref_tab_test_{Guid.NewGuid():N}.json");
                var mainVm = new CazadorYTM.Gui.ViewModels.MainViewModel(configPath: tempCfg, enableAutoUpdateCheck: false);
                var mainWindow = new MainWindow { DataContext = mainVm };
                try
                {
                    mainVm.OpenOrFocusTab(CazadorYTM.Gui.ViewModels.MainTabType.History);
                    mainVm.OpenOrFocusTab(CazadorYTM.Gui.ViewModels.MainTabType.Player);
                    var root = (FrameworkElement)mainWindow.Content;
                    root.Measure(new Size(1080, 780));
                    root.Arrange(new Rect(0, 0, 1080, 780));
                    root.UpdateLayout();
                    var mainTabs = Assert.IsType<TabControl>(mainWindow.FindName("MainTabs"));
                    Assert.True(mainTabs.Items.Count >= 3);
                    mainTabs.SelectedIndex = 0;

                    SendTabKey(mainWindow, ModifierKeys.Control);
                    Assert.Equal(1, mainTabs.SelectedIndex);
                    SendTabKey(mainWindow, ModifierKeys.Control | ModifierKeys.Shift);
                    Assert.Equal(0, mainTabs.SelectedIndex);
                    SendTabKey(mainWindow, ModifierKeys.Control | ModifierKeys.Shift);
                    Assert.Equal(mainTabs.Items.Count - 1, mainTabs.SelectedIndex);
                }
                finally
                {
                    mainVm.Dispose();
                    try { if (System.IO.File.Exists(tempCfg)) System.IO.File.Delete(tempCfg); } catch { }
                }
            }
            finally
            {
                CazadorYTM.Gui.Accessibility.ListBoxNavigationHelper.ModifiersOverride = previousOverride;
            }
        });
    }

    private static void SendTabKey(UIElement target, ModifierKeys modifiers)
    {
        var previous = CazadorYTM.Gui.Accessibility.ListBoxNavigationHelper.ModifiersOverride;
        CazadorYTM.Gui.Accessibility.ListBoxNavigationHelper.ModifiersOverride = () => modifiers;
        try
        {
            var args = new KeyEventArgs(
                Keyboard.PrimaryDevice,
                WpfTestHost.PresentationSource,
                0,
                Key.Tab)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            target.RaiseEvent(args);
            Assert.True(args.Handled);
        }
        finally
        {
            CazadorYTM.Gui.Accessibility.ListBoxNavigationHelper.ModifiersOverride = previous;
        }
    }
}
