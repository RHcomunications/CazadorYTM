namespace CazadorYTM.Tests;

using CazadorYTM.Core.Models;
using Xunit;

public class Phase3RegressionTests
{
    [Fact]
    public void LyricLine_ParseLrc_StripsEnhancedWordTimestampsAndReplacesEmptyPauses()
    {
        var rawLrc = @"[00:05.00]
[00:10.00]Hello <00:10.50>world <00:11.00>today";

        var lines = LyricLine.ParseLrc(rawLrc);

        Assert.Equal(2, lines.Count);
        Assert.Equal("♪", lines[0].Text);
        Assert.Equal("Hello world today", lines[1].Text);
    }
}
