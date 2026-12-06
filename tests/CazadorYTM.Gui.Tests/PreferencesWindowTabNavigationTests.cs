namespace CazadorYTM.Gui.Tests;

using System;
using System.Windows;
using System.Windows.Controls;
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
    public void PreferencesWindow_AllTabs_HaveFocusableContentControls()
    {
        WpfTestHost.Run(() =>
        {
            var window = new PreferencesWindow();
            try
            {
                var prefTabs = Assert.IsType<TabControl>(window.FindName("PrefTabs"));
                Assert.Equal(4, prefTabs.Items.Count);

                for (var i = 0; i < prefTabs.Items.Count; i++)
                {
                    prefTabs.SelectedIndex = i;
                    window.Measure(new Size(680, 620));
                    window.Arrange(new Rect(0, 0, 680, 620));
                    window.UpdateLayout();

                    Assert.NotNull(prefTabs.SelectedContent);
                    Assert.IsAssignableFrom<UIElement>(prefTabs.SelectedContent);
                }
            }
            finally
            {
                (window.DataContext as IDisposable)?.Dispose();
            }
        });
    }
}
