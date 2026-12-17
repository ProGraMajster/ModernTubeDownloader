using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, "en")]
    [InlineData(true, "pl")]
    [Trait("Fixture", "Stage3LUI")]
    public Task ExpertPreviewAndConfirmedExportUseTheSameSelectionFromBothShells(bool modern, string language) =>
        CheckExpertVideoFlowAsync(modern, language, watchProcesses: false);

    [Stage3LOfflineFact]
    [Trait("Fixture", "Stage3LOffline")]
    public Task ExpertMetadataAndShortcutsRunWithoutHttpOrNewProcesses() =>
        CheckExpertVideoFlowAsync(modern: true, "pl", watchProcesses: true);

    private static async Task CheckExpertVideoFlowAsync(bool modern, string language, bool watchProcesses)
    {
        using var fixture = new Fixture();
        using var http = new HttpClient(new ExpertNetworkProbe(out var network));
        using var services = await fixture.Services(AppThemeMode.Dark, http);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        services.Localization.SetLanguage(language);
        services.Settings.Current.ExpertCacheEnabled = watchProcesses;

        var requests = 0;
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var origin = builder.Build();
        origin.MapGet("/{**path}", () => { Interlocked.Increment(ref requests); return Results.Text("fixture"); });
        await origin.StartAsync();
        using (var probe = new HttpClient()) Assert.Equal("fixture", await probe.GetStringAsync(origin.Urls.Single() + "/health"));
        var input = Path.Combine(fixture.Root, "selection.json");
        var previous = Path.Combine(fixture.Root, "stale.json");
        var destination = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mtd-3l-ui-output-" + Guid.NewGuid().ToString("N")));
        await File.WriteAllTextAsync(input, ExpertInput(origin.Urls.Single(), Stage3LMetadataTests.Id, Stage3LMetadataTests.Title));
        await File.WriteAllTextAsync(previous, Stage3LMetadataTests.PublicSidecar("", "Zyxwvuts123", "Previous selection"));
        var selectedBytes = await File.ReadAllBytesAsync(input);
        try
        {
            using var host = ModernFormsTestHost.Create();
            using var owner = new MainForm(services, classicUi: !modern, backgroundActivation: true);
            var shell = host.Show(owner, 1100, 800);
            ExpertVideoMetadataForm? child = null;
            TestWindowHost? cli = null;
            var countSelections = 0;
            var stale = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var expert = new YtDlpExpertForm(services, async service =>
            {
                using var dialog = new ExpertVideoMetadataForm(service, services.Localization,
                    _ => ++countSelections == 1 ? stale.Task : Task.FromResult<string?>(input),
                    _ => Task.FromResult<string?>(destination.FullName));
                child = dialog;
                await host.ShowDialog(dialog, cli!, new TestViewport(690, 550)).DialogCompletion!;
            });
            cli = host.ShowDialog(expert, shell, new TestViewport(690, 705));
            using var current = Process.GetCurrentProcess();
            using var job = watchProcesses ? StartMonitoring(current) : null;
            if (job is not null) Pump(host, () => ReadJob(job).ActiveProcesses == 1);
            var processesBefore = job is null ? 0 : ReadJob(job).TotalProcesses;
            var observedRequests = Volatile.Read(ref requests);
            var countHttp = network.Total;
            Click(host, Root(expert), "ExpertVideoMetadata");
            Pump(host, () => child is not null && countSelections == 1);
            var root = Root(child!);
            Click(host, root, "ExpertVideoOpen");
            var facts = Find<TextBox>(root, "ExpertVideoFacts");
            Pump(host, () => facts.Text.Contains(Stage3LMetadataTests.Url, StringComparison.Ordinal));
            Assert.Equal(selectedBytes, File.ReadAllBytes(input));
            stale.SetResult(previous);
            Ui(host, () => { });
            Assert.Contains(Stage3LMetadataTests.Title, facts.Text);
            Assert.DoesNotContain("Previous selection", facts.Text);
            Assert.DoesNotContain("PRIVATE_", facts.Text);
            Click(host, root, "ExpertVideoFolder");
            Pump(host, () => Find<Button>(root, "ExpertVideoReview").Enabled);
            Click(host, root, "ExpertVideoReview");
            var review = Find<TextBox>(root, "ExpertVideoTargets");
            Pump(host, () => Find<Button>(root, "ExpertVideoExport").Enabled);
            Assert.Contains(".desktop", review.Text);
            Assert.Contains(".webloc", review.Text);
            Assert.Contains(Stage3LMetadataTests.Url, review.Text);
            string? competitor = null;
            if (modern)
            {
                competitor = review.Text.Split(Environment.NewLine).Single(line => line.Contains(".desktop  ·", StringComparison.Ordinal))
                    .Split("  ·  ", StringSplitOptions.None)[0];
                File.WriteAllText(competitor, "other program's file");
            }
            File.Copy(previous, input, overwrite: true);
            Click(host, root, "ExpertVideoExport");
            Pump(host, () => Find<Label>(root, "ExpertVideoStatus").Text.Contains(services.Localization["ExpertVideo.Saved"]));
            if (competitor is { } foreign)
            {
                Assert.Contains(services.Localization["OutputOptions.OutputCollision"], Find<Label>(root, "ExpertVideoStatus").Text);
                Assert.Equal("other program's file", File.ReadAllText(foreign));
                Assert.Equal(services.Localization["ExpertVideo.Retry"], Find<Button>(root, "ExpertVideoExport").Text);
                File.Move(foreign, foreign + ".foreign");
                Click(host, root, "ExpertVideoExport");
                Pump(host, () => !Find<Button>(root, "ExpertVideoExport").Enabled && File.Exists(foreign) &&
                    !Find<Label>(root, "ExpertVideoStatus").Text.Contains(services.Localization["OutputOptions.OutputCollision"]));
                Assert.Equal("other program's file", File.ReadAllText(foreign + ".foreign"));
            }
            var outputs = destination.GetFiles().Where(file => file.Extension is ".webloc" or ".desktop").ToArray();
            Assert.Equal(2, outputs.Length);
            var video = new ExpertVideoPreview(ExpertVideoSchema.Mtd,
                new(Stage3LMetadataTests.Id, Stage3LMetadataTests.Title, null, null, null, null, null, null, Stage3LMetadataTests.Url), null);
            Stage3LMetadataTests.ValidatePublished(new(video, destination.FullName,
                [.. outputs.Select(file => new ExpertShortcutTarget(file.Extension == ".webloc" ? ExpertShortcutFormat.Webloc :
                    ExpertShortcutFormat.Desktop, file.FullName, false))]));
            Assert.Equal(File.ReadAllText(previous), File.ReadAllText(input));
            Assert.Equal(observedRequests, Volatile.Read(ref requests));
            Assert.Equal(countHttp, network.Total);
            if (job is not null)
            {
                var after = ReadJob(job);
                Assert.Equal(processesBefore, after.TotalProcesses);
                if (Environment.GetEnvironmentVariable("MTD_STAGE3L_OFFLINE_EVIDENCE") is { } evidence)
                    File.WriteAllText(evidence, JsonSerializer.Serialize(new
                    {
                        processCountBefore = processesBefore, processCountAfter = after.TotalProcesses,
                        sourceRequestsDuringFlow = Volatile.Read(ref requests) - observedRequests,
                        appHttpRequestsDuringFlow = network.Total - countHttp,
                        shortcutFiles = outputs.Length
                    }));
            }
            Assert.Empty(services.Queue.Snapshot());
            Assert.Empty(services.History.Snapshot());
            Assert.False(Directory.Exists(Path.Combine(services.Paths.RootDirectory, "download-archives")));
            Assert.False(Directory.Exists(Path.Combine(services.Paths.RootDirectory, "expert-cache")));
            Ui(host, () => child!.Close());
            Ui(host, () => expert.Close());
        }
        finally
        {
            destination.Delete(recursive: true);
            await services.ShutdownAsync();
        }
    }

    [Fact]
    [Trait("Fixture", "Stage3LUI")]
    public void MetadataAndShortcutResourcesAreAvailableInEveryActiveLanguage()
    {
        var catalog = new ModernTubeDownloader.Localization.LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(key => key.StartsWith("ExpertVideo.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(30, keys.Length);
        foreach (var language in catalog.AvailableLanguages)
        {
            var resources = catalog.GetResources(language);
            Assert.All(keys, key => Assert.True(resources.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
                $"{language}: {key}"));
        }
    }

    private static string ExpertInput(string origin, string id, string title) => JsonSerializer.Serialize(new
    {
        id, title, extractor = "youtube", extractor_key = "Youtube", _type = "video", availability = "public",
        webpage_url = "https://www.youtube.com/watch?v=" + id,
        thumbnail = origin + "/PRIVATE_THUMBNAIL", url = origin + "/PRIVATE_STREAM",
        formats = new[] { new { url = origin + "/PRIVATE_STREAM" } },
        http_headers = new { cookie = "PRIVATE_COOKIE", authorization = "PRIVATE_TOKEN" },
        comments = new[] { new { text = "PRIVATE_COMMENT" } },
        requested_downloads = new[] { new { filepath = "C:\\PRIVATE_PATH" } }
    });

    private sealed class ExpertNetworkProbe : HttpMessageHandler
    {
        private int total;
        internal int Total => Volatile.Read(ref total);
        internal ExpertNetworkProbe(out ExpertNetworkProbe counter) => counter = this;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref total);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        }
    }

    private static SafeFileHandle StartMonitoring(Process current)
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid || !AssignProcessToJobObject(job, current.SafeHandle))
        {
            var error = Marshal.GetLastWin32Error();
            job.Dispose();
            throw new Win32Exception(error, "Could not observe the isolated test host's child processes.");
        }
        var baseline = ReadJob(job).TotalProcesses;
        using var child = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c exit 0")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        Assert.True(child.WaitForExit(5000));
        Assert.True(ReadJob(job).TotalProcesses > baseline, "The calibration child was not observed.");
        return job;
    }

    private static JobAccounting ReadJob(SafeFileHandle job) =>
        QueryInformationJobObject(job, 1, out var info, Marshal.SizeOf<JobAccounting>(), out _) ? info :
        throw new Win32Exception(Marshal.GetLastWin32Error());

    [StructLayout(LayoutKind.Sequential)]
    private struct JobAccounting
    {
        public long UserTime, KernelTime, PeriodUserTime, PeriodKernelTime;
        public uint PageFaults, TotalProcesses, ActiveProcesses, TerminatedProcesses;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(SafeFileHandle job, int informationClass, out JobAccounting info,
        int size, out int returned);
}

internal sealed class Stage3LOfflineFactAttribute : FactAttribute
{
    public Stage3LOfflineFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3L_OFFLINE") != "1")
            Skip = "Run the Stage 3L offline fixture alone to observe the test host process boundary.";
    }
}
