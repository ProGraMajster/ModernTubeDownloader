using System.Reflection;
using System.Runtime.Versioning;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Core.Tests;

public sealed class PortabilityTests
{
    [Fact]
    public void CoreTargetsPortableDotNetAndHasNoPlatformDependenciesOrNativeImports()
    {
        var core = typeof(FormatSelector).Assembly;
        Assert.Equal(".NETCoreApp,Version=v11.0", core.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName);
        Assert.Empty(core.GetCustomAttributes<SupportedOSPlatformAttribute>());
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "System.Runtime", "System.Collections", "System.Collections.Immutable", "System.Linq",
            "System.Text.Json", "System.Text.RegularExpressions", "System.Memory", "System.Net.Primitives",
            // The portable yt-dlp client catalog validates complete normalized rows via SHA256.HashData.
            "System.Security.Cryptography",
            // Collection expression lowering can reference managed interop helpers.
            "System.Runtime.InteropServices"
        };
        Assert.All(core.GetReferencedAssemblies(), reference => Assert.Contains(reference.Name!, allowed));
        var digest = Assert.Single(core.GetReferencedAssemblies(), reference => reference.Name == "System.Security.Cryptography");
        Assert.Equal(typeof(System.Security.Cryptography.SHA256).Assembly.GetName().FullName, digest.FullName);
        foreach (var type in core.GetTypes())
        {
            Assert.Empty(type.GetCustomAttributes<SupportedOSPlatformAttribute>());
            Assert.All(type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Static | BindingFlags.Instance), method =>
                Assert.False(method.Attributes.HasFlag(MethodAttributes.PinvokeImpl), method.ToString()));
        }
    }

    [Fact]
    public void MetadataKeepsWireTypesAndSelectsTheSameFormatFromStringNumbers()
    {
        const string metadata = """
            {"id":"media","duration":"90","formats":[{"format_id":"22","height":"720","ext":"mp4",
              "vcodec":"avc1.123","acodec":"mp4a.40.2"}],"future":{"flag":true}}
            """;
        const string url = "https://example.test/video";
        var parsed = YtDlpMetadataReader.ReadVideo(["earlier output", metadata, ""], url);
        Assert.Equal("media", parsed.Id);
        Assert.Equal(url, parsed.WebpageUrl);
        Assert.Equal(url, parsed.OriginalUrl);
        Assert.True(parsed.AdditionalData["future"].GetProperty("flag").GetBoolean());
        Assert.Equal(90, parsed.DurationSeconds);
        Assert.Equal("22", FormatSelector.Select(parsed, QualityPreset.Find("720"), PreferredVideoContainer.Mp4).VideoFormatId);
        Assert.Throws<InvalidDataException>(() => YtDlpMetadataReader.ReadVideo(["{bad json"], url));
    }

    [Fact]
    public void SharedPresetResolutionPreservesExplicitOffAndOwnsMutableInputs()
    {
        var defaults = new DownloadPreferences(QualityPreset.Find("1080"), PreferredVideoContainer.Mp4,
            new() { Enabled = true, Languages = ["en"] }, new(), new(true, true, true, true));
        var manual = new SubtitleOptions { Enabled = true, Languages = ["pl"] };
        var preset = new DownloadPreferenceOverrides("480", PreferredVideoContainer.Mkv, manual, IncludeThumbnail: false);
        var result = DownloadPreferenceResolver.Resolve(defaults, preset, new("720", StoreMetadata: false), MediaTimeRange.Full);
        manual.Languages.Clear();
        Assert.Equal("720", result.Quality.Id);
        Assert.Equal(PreferredVideoContainer.Mkv, result.Container);
        Assert.Equal(["pl"], result.Subtitles.Languages);
        Assert.False(result.Output.StoreMetadata);
        Assert.False(result.Output.IncludeThumbnail);
        var range = new MediaTimeRange(MediaRangeMode.Custom, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        var conflict = Assert.Throws<DownloadOptionException>(() =>
            DownloadPreferenceResolver.Resolve(defaults, new(), new(), range));
        Assert.Equal(DownloadOptionIssue.RangeConflict, conflict.Issue);
        Assert.False(DownloadPreferenceResolver.Resolve(defaults, new(), new(Subtitles: new()), range).Subtitles.Enabled);
    }
}
