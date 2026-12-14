using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Core.Tests;

public sealed class MediaSourceAddressTests
{
    [Theory]
    [InlineData("https://example.test/zażółć?q=1", true)]
    [InlineData("http://127.0.0.1:8000/media", true)]
    [InlineData("https://[::1]/media", true)]
    [InlineData("https://user:password@example.test/media", false)]
    [InlineData("file:///data/local/media.mp4", false)]
    [InlineData("example.test/media", false)]
    [InlineData("", false)]
    public void AllowsAbsoluteHttpWithoutEmbeddedCredentials(string value, bool expected) =>
        Assert.Equal(expected, MediaSourceAddress.IsHttpMediaAddress(value));
}
