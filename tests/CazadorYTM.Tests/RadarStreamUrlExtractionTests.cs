namespace CazadorYTM.Tests;

using CazadorYTM.Core.Services;
using Xunit;

public class RadarStreamUrlExtractionTests
{
    [Fact]
    public void ExtractFirstValidStreamUrl_ReturnsFirstHttpUrlIgnoringNoise()
    {
        var stdout = "WARNING: something\nhttps://rr1---sn.googlevideo.com/videoplayback?id=123\nhttps://other.example/stream";
        var url = RadarService.ExtractFirstValidStreamUrl(stdout);
        Assert.Equal("https://rr1---sn.googlevideo.com/videoplayback?id=123", url);
    }

    [Fact]
    public void ExtractFirstValidStreamUrl_ReturnsNullWhenNoUrlPresent()
    {
        Assert.Null(RadarService.ExtractFirstValidStreamUrl("ERROR: not available"));
        Assert.Null(RadarService.ExtractFirstValidStreamUrl(string.Empty));
        Assert.Null(RadarService.ExtractFirstValidStreamUrl(null));
    }
}
