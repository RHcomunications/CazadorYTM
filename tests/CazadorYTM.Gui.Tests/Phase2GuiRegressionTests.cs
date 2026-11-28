namespace CazadorYTM.Gui.Tests;

using CazadorYTM.Core.Models;
using CazadorYTM.Gui.Services;
using Xunit;

public class Phase2GuiRegressionTests
{
    [Theory]
    [InlineData("https://evilyoutube.com/watch?v=dQw4w9WgXcQ", null)]
    [InlineData("https://notyoutube.com/watch?v=dQw4w9WgXcQ", null)]
    [InlineData("https://youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://music.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    public void RadarActionService_GetVideoId_RejectsSpoofedYouTubeHosts(string url, string? expectedId)
    {
        var entry = new DownloadEntry { Url = url };
        Assert.Equal(expectedId, RadarActionService.GetVideoId(entry));
    }
}
