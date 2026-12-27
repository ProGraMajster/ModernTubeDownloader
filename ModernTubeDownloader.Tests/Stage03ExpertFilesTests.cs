using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory]
    [InlineData("_type", "{}")]
    [InlineData("live_status", "true")]
    [InlineData("is_live", "true")]
    public async Task Stage03ExpertMalformedDeclarationsCannotRefreshOrExport(string name, string invalid)
    {
        var source = Stage3OCommentTests.Url;
        var id = Stage3OCommentTests.Id;
        var data = JsonSerializer.SerializeToNode(new { id, webpage_url = source, extractor_key = "Youtube",
            availability = "public", title = "Changed" })!;
        data[name] = System.Text.Json.Nodes.JsonNode.Parse(invalid);
        var json = data.ToJsonString();
        Directory.CreateDirectory(root);
        var input = Path.Combine(root, "invalid.json");
        await File.WriteAllTextAsync(input, json);
        var preview = await YtDlpExpertService.OpenVideoMetadataAsync(input, default);
        Assert.NotNull(preview.SourceIssue);
        var old = new PublicVideoMetadata(id, "Previous", null, null, null, 123, null, null, source);
        var request = new LocalCommentRequest(source, id, null, false);
        var error = Assert.Throws<InvalidDataException>(() => DownloadArtifactPublisher.JsonRefresh.Project(json, request, old));
        Assert.Equal("Refresh.Identity", error.Message);
        data.AsObject().Remove(name);
        var updated = DownloadArtifactPublisher.JsonRefresh.Project(data.ToJsonString(), request, old);
        Assert.Equal("Changed", updated.Title);
        Assert.Equal(123, updated.Duration);
        Assert.Equal("Previous", old.Title);
        Assert.Equal(json, await File.ReadAllTextAsync(input));
    }
}

public sealed partial class ExperiencePresentationTests
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetPrivateProfileStringW", ExactSpelling = true)]
    private static extern uint ReadShortcutValue(string section, string key, string fallback, StringBuilder value,
        int capacity, string file);

    [Theory]
    [InlineData(true, "pl")]
    [InlineData(false, "en")]
    [InlineData(false, "pl")]
    [InlineData(true, "en")]
    public async Task Stage03ExpertWindowsUrlAndJsonFingerprintAreShownBeforeCommit(bool modern, string language)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        app.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        app.Localization.SetLanguage(language);
        var target = Directory.CreateTempSubdirectory("mtd-expert-03-");
        try
        {
            var input = Path.Combine(fixture.Root, "input.json");
            var original = Stage3LMetadataTests.PublicSidecar("PRIVATE");
            await File.WriteAllTextAsync(input, original);
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(app, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1200, 900);
            using var metadata = new ExpertVideoMetadataForm(new(app.Paths, app.Tools), app.Localization,
                _ => Task.FromResult<string?>(input), _ => Task.FromResult<string?>(target.FullName));
            var modal = host.ShowDialog(metadata, shell, new TestViewport(690, 550));
            var panel = Root(metadata);
            var windows = Find<CheckBox>(panel, "ExpertVideoWindowsUrl");
            Pump(host, () => windows.Enabled && Find<TextBox>(panel, "ExpertVideoFacts").Text.Contains(Stage3LMetadataTests.Url));
            Assert.False(windows.Checked);
            Ui(host, () =>
            {
                Find<CheckBox>(panel, "ExpertVideoDesktop").Checked = false;
                Find<CheckBox>(panel, "ExpertVideoWebloc").Checked = false;
                windows.Checked = true;
            });
            Click(host, panel, "ExpertVideoFolder");
            Pump(host, () => Find<Button>(panel, "ExpertVideoReview").Enabled);
            Click(host, panel, "ExpertVideoReview");
            Pump(host, () => Find<Button>(panel, "ExpertVideoExport").Enabled);
            Assert.Contains(".url", Find<TextBox>(panel, "ExpertVideoTargets").Text);
            Assert.Empty(target.GetFiles());
            Click(host, panel, "ExpertVideoExport");
            Pump(host, () => windows.Enabled && target.GetFiles().Length == 1);
            var file = Assert.Single(target.GetFiles());
            Assert.Equal(".url", file.Extension);
            var result = new StringBuilder(512);
            Assert.True(ReadShortcutValue("InternetShortcut", "URL", "", result, result.Capacity, file.FullName) > 0);
            Assert.Equal(Stage3LMetadataTests.Url, result.ToString());
            Ui(host, metadata.Close);
            Pump(host, () => modal.IsClosed);
            var id = Guid.NewGuid();
            using var refresh = new JsonRefreshForm(app, new DownloadQueueItem { Id = id, Title = "Test" });
            host.ShowDialog(refresh, shell, new TestViewport(740, 600));
            Ui(host, () => refresh.Present(new()
            {
                Job = id, Name = "input.json", OldCount = 0, NewCount = 1, Changes = ["comments"],
                Removed = [], RemovedComments = 0, Json = original, Proof = "", Location = 0,
                CompletedAt = DateTimeOffset.UtcNow, Unchanged = false
            }));
            var text = Find<Label>(Root(refresh), "RefreshResult").Text;
            Assert.DoesNotContain("PRIVATE", text);
            Assert.Contains(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(original))), text.Replace(" ", ""));
            Click(host, Root(refresh), "RefreshCancel");
            Assert.Equal(original, File.ReadAllText(input));
        }
        finally
        {
            await app.ShutdownAsync();
            target.Delete(recursive: true);
        }
    }
}
