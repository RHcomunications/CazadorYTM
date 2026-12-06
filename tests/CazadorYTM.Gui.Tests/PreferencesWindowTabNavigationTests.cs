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
}
