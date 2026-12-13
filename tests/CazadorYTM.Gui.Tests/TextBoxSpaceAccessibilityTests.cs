namespace CazadorYTM.Gui.Tests;

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.Accessibility;
using CazadorYTM.Gui.Views;
using Xunit;

[Collection("WPF")]
public class TextBoxSpaceAccessibilityTests
{
    [Theory]
    [InlineData(ModifierKeys.None)]
    [InlineData(ModifierKeys.Shift)]
    public void SpaceKey_InDownloadHistoryAndRadarTextBoxes_AnnouncesOnceAndInsertsSpace(ModifierKeys modifiers)
    {
        WpfTestHost.Run(() =>
        {
            TextBoxSpaceAnnouncer.Register();
            var expectedAnnouncement = LocalizationService.Instance["A11ySpace"];
            var announcements = new List<string>();
            Action<string> handler = msg => announcements.Add(msg);
            var previousModifiers = ListBoxNavigationHelper.ModifiersOverride;

            AccessibilityAnnouncer.AnnouncementRequested += handler;
            try
            {
                ListBoxNavigationHelper.ModifiersOverride = () => modifiers;

                var downloadView = new DownloadView();
                var historyView = new HistoryView();
                var radarView = new RadarView();

                var inputs = new[]
                {
                    Assert.IsType<TextBox>(downloadView.FindName("TxtInput")),
                    Assert.IsType<TextBox>(historyView.FindName("TxtSearchHistory")),
                    Assert.IsType<TextBox>(radarView.FindName("TxtRadarFilter"))
                };

                var spaceCommandName = modifiers == ModifierKeys.Shift ? "ShiftSpace" : "Space";
                var spaceCmdProp = typeof(EditingCommands).GetProperty(
                    spaceCommandName,
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                var spaceCommand = Assert.IsAssignableFrom<RoutedCommand>(spaceCmdProp!.GetValue(null));

                foreach (var tb in inputs)
                {
                    announcements.Clear();
                    tb.Text = "hola";
                    tb.CaretIndex = tb.Text.Length;

                    var args = new KeyEventArgs(
                        Keyboard.PrimaryDevice,
                        WpfTestHost.PresentationSource,
                        0,
                        Key.Space)
                    {
                        RoutedEvent = Keyboard.PreviewKeyDownEvent
                    };

                    tb.RaiseEvent(args);

                    Assert.False(args.Handled, $"Key.Space must not set e.Handled in {tb.Name}.");
                    Assert.Single(announcements);
                    Assert.Equal(expectedAnnouncement, announcements[0]);

                    // Verify WPF space insertion still works normally when PreviewKeyDown leaves e.Handled = false
                    Assert.True(spaceCommand.CanExecute(null, tb));
                    spaceCommand.Execute(null, tb);
                    Assert.Equal("hola ", tb.Text);
                }
            }
            finally
            {
                AccessibilityAnnouncer.AnnouncementRequested -= handler;
                ListBoxNavigationHelper.ModifiersOverride = previousModifiers;
            }
        });
    }

    [Fact]
    public void SpaceAnnouncer_CoversRichTextBoxAndPasswordBox_AndRespectsModifiersReadOnlyAndFlag()
    {
        WpfTestHost.Run(() =>
        {
            TextBoxSpaceAnnouncer.Register();
            var expectedAnnouncement = LocalizationService.Instance["A11ySpace"];
            var announcements = new List<string>();
            Action<string> handler = msg => announcements.Add(msg);
            var previousModifiers = ListBoxNavigationHelper.ModifiersOverride;
            var previousEnabled = TextBoxSpaceAnnouncer.Enabled;

            AccessibilityAnnouncer.AnnouncementRequested += handler;
            try
            {
                ListBoxNavigationHelper.ModifiersOverride = () => ModifierKeys.None;

                // RichTextBox and PasswordBox announce once
                var richTextBox = new RichTextBox();
                var passwordBox = new PasswordBox();
                foreach (var control in new Control[] { richTextBox, passwordBox })
                {
                    announcements.Clear();
                    var args = new KeyEventArgs(Keyboard.PrimaryDevice, WpfTestHost.PresentationSource, 0, Key.Space)
                    {
                        RoutedEvent = Keyboard.PreviewKeyDownEvent
                    };
                    control.RaiseEvent(args);
                    Assert.False(args.Handled);
                    Assert.Single(announcements);
                    Assert.Equal(expectedAnnouncement, announcements[0]);
                }

                // ReadOnly TextBox does not announce
                announcements.Clear();
                var readOnlyTb = new TextBox { IsReadOnly = true };
                readOnlyTb.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, WpfTestHost.PresentationSource, 0, Key.Space)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent
                });
                Assert.Empty(announcements);

                // Ctrl+Space does not announce
                ListBoxNavigationHelper.ModifiersOverride = () => ModifierKeys.Control;
                var editableTb = new TextBox();
                editableTb.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, WpfTestHost.PresentationSource, 0, Key.Space)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent
                });
                Assert.Empty(announcements);

                // Disabling the single flag turns off announcements completely
                ListBoxNavigationHelper.ModifiersOverride = () => ModifierKeys.None;
                TextBoxSpaceAnnouncer.Enabled = false;
                editableTb.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, WpfTestHost.PresentationSource, 0, Key.Space)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent
                });
                Assert.Empty(announcements);
            }
            finally
            {
                TextBoxSpaceAnnouncer.Enabled = previousEnabled;
                AccessibilityAnnouncer.AnnouncementRequested -= handler;
                ListBoxNavigationHelper.ModifiersOverride = previousModifiers;
            }
        });
    }
}
