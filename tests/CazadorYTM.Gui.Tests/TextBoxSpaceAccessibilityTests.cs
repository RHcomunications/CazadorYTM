namespace CazadorYTM.Gui.Tests;

using System.Windows.Controls;
using System.Windows.Input;
using CazadorYTM.Gui.Views;
using Xunit;

[Collection("WPF")]
public class TextBoxSpaceAccessibilityTests
{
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
