namespace CazadorYTM.Tests;

using System.Text.Json;
using CazadorYTM.Core.Models;
using CazadorYTM.Core.Services;
using Xunit;

public class FileVerifierStreamRulesTests
{
    private static ResultadoArchivo Evaluate(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var formatInfo = root.TryGetProperty("format", out var f) ? f : default;
        var streams = root.TryGetProperty("streams", out var s) ? s : default;
        var result = new ResultadoArchivo("test.media");
        FileVerifier.EvaluateProbeMetadata(formatInfo, streams, result);
        return result;
    }

    [Fact]
    public void VideoWithoutAudio_IsWarningNotError()
    {
        var r = Evaluate("{\"format\":{\"duration\":\"12.5\"},\"streams\":[{\"codec_type\":\"video\",\"codec_name\":\"h264\"}]}");
        Assert.True(r.Ok);
        Assert.Empty(r.Errores);
        Assert.Single(r.Advertencias);
    }

    [Fact]
    public void NoAudioAndNoVideo_IsError()
    {
        var r = Evaluate("{\"format\":{\"duration\":\"12.5\"},\"streams\":[{\"codec_type\":\"subtitle\"}]}");
        Assert.False(r.Ok);
        Assert.NotEmpty(r.Errores);
    }

    [Fact]
    public void ZeroDuration_IsError()
    {
        var r = Evaluate("{\"format\":{\"duration\":\"0\"},\"streams\":[{\"codec_type\":\"audio\",\"codec_name\":\"mp3\"}]}");
        Assert.False(r.Ok);
        Assert.NotEmpty(r.Errores);
    }

    [Fact]
    public void ValidAudioWithPositiveDuration_HasNoErrors()
    {
        var r = Evaluate("{\"format\":{\"duration\":\"180.2\"},\"streams\":[{\"codec_type\":\"audio\",\"codec_name\":\"mp3\"}]}");
        Assert.True(r.Ok);
        Assert.Empty(r.Errores);
        Assert.Empty(r.Advertencias);
    }
}
