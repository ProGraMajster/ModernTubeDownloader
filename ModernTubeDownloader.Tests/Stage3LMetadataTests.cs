using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3LMetadataTests : IDisposable
{
    internal const string Id = "dQw4w9WgXcQ";
    internal const string Url = "https://www.youtube.com/watch?v=" + Id;
    internal const string Title = "Zażółć 😀 & <film> / clip";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("mtd-3l-");

    [Fact]
    [Trait("Fixture", "Stage3L")]
    public async Task MovedPublicSidecarKeepsOnlyApprovedFieldsAndExportsItsCapturedIdentity()
    {
        var (expert, folder) = CreateExpert();
        var original = await Put("original.json", PublicSidecar(new('x', LocalVideoComments.MaximumBytes - 256)));
        var input = Path.Combine(root.CreateSubdirectory("moved").FullName, "renamed.data");
        File.Move(original, input);
        var originalBytes = await File.ReadAllBytesAsync(input);
        var video = await YtDlpExpertService.OpenVideoMetadataAsync(input, default);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(input));
        Assert.Equal(ExpertVideoSchema.Mtd, video.Schema);
        Assert.Equal((Id, Title, "Kanał", "20261217", 6.25, Url),
            (video.Fields.Id, video.Fields.Title, video.Fields.Channel, video.Fields.UploadDate, video.Fields.Duration, video.Fields.WebpageUrl));
        Assert.Null(video.Fields.Comments);
        var plan = await expert.ReviewShortcutsAsync(video, folder, Formats(), default);
        var substituted = PublicSidecar("ignored marker", "Zyxwvuts123");
        await File.WriteAllTextAsync(input, substituted);
        Assert.All(await expert.ExportShortcutsAsync(plan, Formats(), default), result => Assert.Null(result.ErrorKey));
        ValidatePublished(plan);
        Assert.Equal(substituted, await File.ReadAllTextAsync(input));
        var files = Directory.GetFiles(folder).Select(Path.GetFileName).ToArray();
        Assert.All(files, name => Assert.Contains($"[{Id}]", name));
        Assert.All(files, name => Assert.Contains("Zażółć 😀", name));
        Assert.Empty(Directory.GetFiles(Path.Combine(root.FullName, "profile"), "*.json", SearchOption.AllDirectories));
    }

    [Stage3LNativeTheory]
    [InlineData("2026.12.06")]
    [InlineData("2026.12.12")]
    [Trait("Fixture", "Stage3LNative")]
    public async Task ReviewedNativeInfoJsonSuppliesFactsAndCanonicalShortcutSource(string version)
    {
        var origin = Path.Combine(Environment.GetEnvironmentVariable("MTD_STAGE3L_NATIVE")!, version);
        var original = Path.Combine(origin, "generate", "clip.info.json");
        var fixture = Path.Combine(origin, "youtube-fixture.info.json");
        var generic = await YtDlpExpertService.OpenVideoMetadataAsync(original, default);
        Assert.Equal(ExpertVideoSchema.YtDlp, generic.Schema);
        Assert.Contains("Stage 3L local fixture", generic.Fields.Title);
        Assert.NotNull(generic.SourceIssue);
        Assert.Null(generic.Fields.WebpageUrl);
        var before = SHA256.HashData(await File.ReadAllBytesAsync(fixture));
        var video = await YtDlpExpertService.OpenVideoMetadataAsync(fixture, default);
        Assert.Equal(ExpertVideoSchema.YtDlp, video.Schema);
        Assert.Equal(Id, video.Fields.Id);
        Assert.Equal("Kanał 3L", video.Fields.Channel);
        Assert.Equal("20261217", video.Fields.UploadDate);
        Assert.Equal(0.6, video.Fields.Duration);
        Assert.Null(video.SourceIssue);
        Assert.Equal(Url, video.Fields.WebpageUrl);
        var (expert, folder) = CreateExpert();
        var plan = await expert.ReviewShortcutsAsync(video, folder, Formats(), default);
        Assert.All(await expert.ExportShortcutsAsync(plan, Formats(), default), result => Assert.Null(result.ErrorKey));
        ValidatePublished(plan);
        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(fixture)));
    }

    [Theory]
    [InlineData("""{"entries":[],"title":"list"}""", "ExpertVideo.Playlist")]
    [InlineData("""{"_type":"multi_video","title":"list"}""", "ExpertVideo.Playlist")]
    [InlineData("""{"_type":"url","extractor_key":"Youtube","id":"dQw4w9WgXcQ"}""", "ExpertVideo.Schema")]
    [InlineData("""{"vehicle":"not a video"}""", "ExpertVideo.Schema")]
    [InlineData("""{"title":"broken","id":""", "ExpertVideo.InvalidJson")]
    [InlineData("""{"id":"dQw4w9WgXcQ","id":"Zyxwvuts123","title":"duplicate"}""", "ExpertVideo.InvalidJson")]
    [InlineData("""{"id":"dQw4w9WgXcQ","title":"duplicate","webpage_url":"","webpage_url":""}""", "ExpertVideo.InvalidJson")]
    [InlineData("""{"title":null,"id":null}""", "ExpertVideo.Incomplete")]
    [Trait("Fixture", "Stage3L")]
    public async Task RefusesOtherShapesBrokenDataAndDuplicateIdentityKeys(string json, string reason)
    {
        var input = await Put("input.json", json);
        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => YtDlpExpertService.OpenVideoMetadataAsync(input, default));
        Assert.Equal(reason, failure.Message);
        Assert.Equal(json, await File.ReadAllTextAsync(input));
    }

    [Theory]
    [InlineData("", null, null, "ExpertVideo.Incomplete")]
    [InlineData("https://www.youtube.com/watch?v=Zyxwvuts123", null, null, "ExpertVideo.Identity")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&v=Zyxwvuts123", null, null, "ExpertVideo.Identity")]
    [InlineData("https://fake.youtube.com/watch?v=dQw4w9WgXcQ", null, null, "ExpertVideo.Identity")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "Generic", "public", "ExpertVideo.Identity")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "Youtube", "private", "ExpertVideo.Availability")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "Youtube", null, "ExpertVideo.Availability")]
    [Trait("Fixture", "Stage3L")]
    public async Task ShowsSafeFactsAndBlocksUnprovenShortcutSources(string page, string? provider, string? state, string error)
    {
        var data = new Dictionary<string, object?>
        {
            ["title"] = "Known title", ["id"] = Id, ["webpage_url"] = page.Length > 0 ? page : null,
            ["duration"] = "unexpected numeric string", ["upload_date"] = "20261350",
            ["url"] = Url, ["http_headers"] = new { cookie = "PRIVATE_COOKIE" }
        };
        if (provider is not null) data["extractor_key"] = provider;
        if (state is not null) data["availability"] = state;
        var input = await Put("input.json", JsonSerializer.Serialize(data));
        var video = await YtDlpExpertService.OpenVideoMetadataAsync(input, default);
        Assert.Equal("Known title", video.Fields.Title);
        Assert.Equal(error, video.SourceIssue);
        Assert.Null(video.Fields.WebpageUrl);
        Assert.Null(video.Fields.Duration);
        Assert.Null(video.Fields.UploadDate);
        var (expert, folder) = CreateExpert();
        await Assert.ThrowsAsync<InvalidDataException>(() => expert.ReviewShortcutsAsync(video, folder, Formats(), default));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    [Trait("Fixture", "Stage3L")]
    public async Task EnforcesByteDepthAndParsingLimitsAndHonorsCancellation()
    {
        const string prefix = """{"title":"ok","id":"checked","extra":""";
        const string valid = """{"title":"ok","id":"checked"}""";
        var maximum = YtDlpExpertService.VideoJsonBytes;
        await Opens(valid.PadRight(maximum));
        await Refuses(valid.PadRight(maximum + 1));
        await Opens(prefix + Nest(YtDlpExpertService.VideoJsonDepth - 2) + "}");
        await Refuses(prefix + Nest(YtDlpExpertService.VideoJsonDepth) + "}");
        await Opens(prefix + Values(YtDlpExpertService.VideoJsonTokens - 16) + "}");
        await Refuses(prefix + Values(YtDlpExpertService.VideoJsonTokens) + "}");
        var path = await Put("cancel.json", valid);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            YtDlpExpertService.OpenVideoMetadataAsync(path, new CancellationToken(canceled: true)));
        var bom = Path.Combine(root.FullName, "bom.json");
        await File.WriteAllTextAsync(bom, valid, new UTF8Encoding(true));
        Assert.Equal("ok", (await YtDlpExpertService.OpenVideoMetadataAsync(bom, default)).Fields.Title);

        static string Nest(int depth) => new string('[', depth) + "0" + new string(']', depth);
        static string Values(int count) => "[" + string.Join(',', Enumerable.Repeat(0, count)) + "]";
        async Task Opens(string content) => Assert.Equal("ok", (await YtDlpExpertService.OpenVideoMetadataAsync(await Put("bound.json", content), default)).Fields.Title);
        async Task Refuses(string content)
        {
            var file = await Put("bound.json", content);
            Assert.Equal("ExpertVideo.Bounds", (await Assert.ThrowsAsync<InvalidDataException>(() =>
                YtDlpExpertService.OpenVideoMetadataAsync(file, default))).Message);
        }
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("LPT¹.txt")]
    [InlineData("Zażółć 😀 & <tag> / ../\\x \u0001\r\nExec=evil")]
    [InlineData("Line\u2028[Desktop Entry]\r\nURL=another\u202e")]
    [Trait("Fixture", "Stage3L")]
    public async Task TitlesCannotEscapeFolderOrInjectShortcutFields(string title)
    {
        var (expert, folder) = CreateExpert();
        var video = await YtDlpExpertService.OpenVideoMetadataAsync(await Put("input.json", PublicSidecar("", title: title)), default);
        var plan = await expert.ReviewShortcutsAsync(video, folder, Formats(), default);
        foreach (var target in plan.Targets)
        {
            Assert.Equal(folder, Path.GetDirectoryName(target.Path));
            Assert.DoesNotContain(Path.GetFileName(target.Path), character => Path.GetInvalidFileNameChars().Contains(character));
            Assert.DoesNotContain('\n', target.Path);
        }
        Assert.All(await expert.ExportShortcutsAsync(plan, Formats(), default), result => Assert.Null(result.ErrorKey));
        ValidatePublished(plan);
    }

    [Fact]
    [Trait("Fixture", "Stage3L")]
    public async Task SameLongTitleRetainsDistinctIdentityAndLateForeignFileSurvivesPartialRetry()
    {
        var (expert, folder) = CreateExpert();
        var title = string.Concat(Enumerable.Repeat("😀Żółć", 110));
        var a = await YtDlpExpertService.OpenVideoMetadataAsync(await Put("a", PublicSidecar("", title: title)), default);
        var b = await YtDlpExpertService.OpenVideoMetadataAsync(await Put("b", PublicSidecar("", "Zyxwvuts123", title)), default);
        var plan = await expert.ReviewShortcutsAsync(a, folder, Formats(), default);
        var other = await expert.ReviewShortcutsAsync(b, folder, Formats(), default);
        Assert.Empty(plan.Targets.Select(file => file.Path).Intersect(other.Targets.Select(file => file.Path)));
        Assert.All(plan.Targets, file => Assert.Contains($"[{Id}]", file.Path));

        var late = plan.Targets.Single(target => target.Format == ExpertShortcutFormat.Desktop);
        await File.WriteAllBytesAsync(late.Path, "foreign destination"u8.ToArray());
        var foreignHash = SHA256.HashData(await File.ReadAllBytesAsync(late.Path));
        var first = await expert.ExportShortcutsAsync(plan, Formats(), default);
        Assert.Equal("OutputOptions.OutputCollision", first.Single(result => result.Target == late).ErrorKey);
        var written = Assert.Single(first, result => result.ErrorKey is null);
        Assert.Equal(foreignHash, SHA256.HashData(await File.ReadAllBytesAsync(late.Path)));
        var saved = await File.ReadAllBytesAsync(written.Target.Path);
        var time = File.GetLastWriteTimeUtc(written.Target.Path);
        File.Move(late.Path, late.Path + ".foreign");
        var retry = await expert.ExportShortcutsAsync(plan, new HashSet<ExpertShortcutFormat> { late.Format }, default);
        Assert.Null(Assert.Single(retry).ErrorKey);
        Assert.Equal(saved, await File.ReadAllBytesAsync(written.Target.Path));
        Assert.Equal(time, File.GetLastWriteTimeUtc(written.Target.Path));
        Assert.Equal(foreignHash, SHA256.HashData(await File.ReadAllBytesAsync(late.Path + ".foreign")));
        ValidatePublished(plan);
    }

    [Fact]
    [Trait("Fixture", "Stage3L")]
    public async Task SpaceDenialAndCancellationLeaveNoPartialOutputAndAllowRetry()
    {
        var probe = new FixtureSpace { Free = 0 };
        var (expert, folder) = CreateExpert(probe);
        var video = await YtDlpExpertService.OpenVideoMetadataAsync(await Put("input.json", PublicSidecar("")), default);
        var plan = await expert.ReviewShortcutsAsync(video, folder, Formats(), default);
        Assert.All(await expert.ExportShortcutsAsync(plan, Formats(), default), result => Assert.Equal("Storage.LowSpace", result.ErrorKey));
        Assert.All(await expert.ExportShortcutsAsync(plan, Formats(), new CancellationToken(true)),
            result => Assert.Equal("Expert.Cancelled", result.ErrorKey));
        Assert.Empty(Directory.GetFileSystemEntries(folder));
        probe.Free = long.MaxValue;
        var directory = new DirectoryInfo(folder);
        using var user = WindowsIdentity.GetCurrent();
        var acl = directory.GetAccessControl();
        var deny = new FileSystemAccessRule(user.User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        acl.AddAccessRule(deny);
        directory.SetAccessControl(acl);
        try
        {
            Assert.All(await expert.ExportShortcutsAsync(plan, Formats(), default), result => Assert.Equal("ExpertVideo.WriteDenied", result.ErrorKey));
            Assert.Empty(Directory.GetFileSystemEntries(folder));
        }
        finally
        {
            acl.RemoveAccessRuleSpecific(deny);
            directory.SetAccessControl(acl);
        }
        Assert.All(await expert.ExportShortcutsAsync(plan, Formats(), default), result => Assert.Null(result.ErrorKey));
        ValidatePublished(plan);
    }

    [Theory]
    [InlineData("--load-info-json fixture.json")]
    [InlineData("--write-webloc-link")]
    [InlineData("--write-desktop-link")]
    [InlineData("--write-webloc")]
    [InlineData("--write-desktop")]
    [Trait("Fixture", "Stage3L")]
    public void GuardedCliAndPresetArgumentPathsRejectNativeShortcutFlags(string option)
    {
        Assert.Throws<ArgumentException>(() => YtDlpExpertService.Prepare(option));
        Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(option));
    }

    [Fact]
    [Trait("Fixture", "Stage3L")]
    public async Task VODStillWritesTheCanonicalWindowsShortcut()
    {
        var primary = await Put("primary.mp4", "test");
        var item = new DownloadQueueItem { VideoId = Id, SourceUrl = $"https://youtu.be/{Id}?si=fixture" };
        var files = await DownloadOutputArtifacts.PrepareAsync(item, new YtDlpOutputIntent(Shortcut: true),
            false, null, root.FullName, primary, [], default);
        var shortcut = Assert.Single(files, file => file.Kind == DownloadArtifactKind.InternetShortcut);
        Assert.Equal("url", shortcut.Format);
        Assert.Equal($"[InternetShortcut]\r\nURL={Url}\r\n", await File.ReadAllTextAsync(shortcut.Source!));
    }

    internal static string PublicSidecar(string comment, string id = Id, string title = Title) =>
        DownloadOutputArtifacts.PublicJson(new DownloadQueueItem
        {
            Title = title, Channel = "Kanał", VideoId = id, SourceUrl = LocalVodSearch.YoutubeUrl(id), DurationSeconds = 6.25
        }, new VideoMetadata { UploadDate = "20261217", Uploader = "Autor" },
            new("limited", 1, true, [new(comment + " PRIVATE_COMMENT", null, null)]));

    internal static HashSet<ExpertShortcutFormat> Formats() => [ExpertShortcutFormat.Webloc, ExpertShortcutFormat.Desktop];

    internal static void ValidatePublished(ExpertShortcutPlan plan)
    {
        foreach (var target in plan.Targets)
        {
            var text = File.ReadAllText(target.Path, new UTF8Encoding(false, true));
            foreach (var marker in new[] { "PRIVATE_COMMENT", "PRIVATE_COOKIE", "PRIVATE_TOKEN", "PRIVATE_PATH", "PRIVATE_STREAM" })
                Assert.DoesNotContain(marker, text);
            if (target.Format == ExpertShortcutFormat.Webloc)
            {
                var plist = XDocument.Parse(text);
                Assert.Null(plist.DocumentType);
                var root = Assert.IsType<XElement>(plist.Root);
                Assert.Equal("plist", root.Name.LocalName);
                Assert.Equal("1.0", Assert.Single(root.Attributes()).Value);
                var dict = Assert.Single(root.Elements());
                Assert.Equal("dict", dict.Name.LocalName);
                Assert.Empty(dict.Attributes());
                Assert.Collection(dict.Elements(),
                    key => { Assert.Equal("key", key.Name.LocalName); Assert.Equal("URL", key.Value); Assert.Empty(key.Elements()); },
                    value => { Assert.Equal("string", value.Name.LocalName); Assert.Equal(Url, value.Value); Assert.Empty(value.Elements()); });
            }
            else
            {
                var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal("[Desktop Entry]", lines[0]);
                Assert.Single(lines, line => line.StartsWith('['));
                var fields = lines.Skip(1).Select(line => line.Split('=', 2)).ToDictionary(parts => parts[0], parts => parts[1]);
                Assert.Equal(new[] { "Name", "Type", "URL" }, fields.Keys.Order());
                Assert.Equal("Link", fields["Type"]);
                Assert.Equal(Url, fields["URL"]);
                Assert.False(string.IsNullOrWhiteSpace(fields["Name"]));
            }
        }
    }

    private (YtDlpExpertService Expert, string Folder) CreateExpert(IQueueStorageProbe? storage = null) =>
        (new YtDlpExpertService(AppPaths.Create(root.CreateSubdirectory("profile").FullName), null!, storage),
            root.CreateSubdirectory("output").FullName);

    private async Task<string> Put(string name, string content)
    {
        var path = Path.Combine(root.FullName, name);
        await File.WriteAllTextAsync(path, content);
        return path;
    }

    public void Dispose() => root.Delete(recursive: true);

    private sealed class FixtureSpace : IQueueStorageProbe
    {
        internal long Free;
        public long? AvailableBytes(string directory) => Free;
        public Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token) => Task.CompletedTask;
    }
}

internal sealed class Stage3LNativeTheoryAttribute : TheoryAttribute
{
    public Stage3LNativeTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3L_NATIVE") is null)
            Skip = "Stage 3L native fixture evidence was not supplied.";
    }
}
