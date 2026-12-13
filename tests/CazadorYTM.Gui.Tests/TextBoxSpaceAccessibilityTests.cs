namespace CazadorYTM.Gui.Tests;

using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using CazadorYTM.Gui.Accessibility;
using CazadorYTM.Gui.Views;
using Xunit;

[Collection("WPF")]
public class TextBoxSpaceAccessibilityTests
{
    [Theory]
    [InlineData("Space")]
    [InlineData("ShiftSpace")]
    public void EditingCommands_SpaceAndShiftSpace_AreDisabledOnTextBox_SoWmCharIsGeneratedForNvda(string commandName)
    {
        WpfTestHost.Run(() =>
        {
            TextBoxSpaceAccessibilityFix.Register();

            var prop = typeof(EditingCommands).GetProperty(
                commandName,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(prop);

            var command = Assert.IsAssignableFrom<RoutedCommand>(prop!.GetValue(null));
            Assert.True(TextBoxSpaceAccessibilityFix.IsSpaceEditingCommand(command));

            var textBox = new TextBox { Text = "hola" };
            var canExecute = command.CanExecute(null, textBox);
            Assert.False(canExecute);
        });
    }

    [Fact]
    public void PlainSpaceKey_InDownloadHistoryAndRadarTextBoxes_IsNotSwallowedByPreviewKeyDown()
    {
        WpfTestHost.Run(() =>
        {
            var downloadView = new DownloadView();
            var historyView = new HistoryView();
            var radarView = new RadarView();

            var inputs = new[]
            {
                Assert.IsType<TextBox>(downloadView.FindName("TxtInput")),
                Assert.IsType<TextBox>(historyView.FindName("TxtSearchHistory")),
                Assert.IsType<TextBox>(radarView.FindName("TxtRadarFilter"))
            };

            foreach (var tb in inputs)
            {
                var args = new KeyEventArgs(
                    Keyboard.PrimaryDevice,
                    WpfTestHost.PresentationSource,
                    0,
                    Key.Space)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent
                };

                tb.RaiseEvent(args);
                Assert.False(args.Handled, $"Key.Space should not be swallowed in {tb.Name}.");
            }
        });
    }
}
