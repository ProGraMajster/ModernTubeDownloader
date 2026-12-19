using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using static ModernTubeDownloader.Tests.Stage3OCommentTests;

namespace ModernTubeDownloader.Tests;

[Trait("Fixture", "Stage3P")]
public sealed class Stage3PFileTests : IDisposable
{
    private readonly string home = Directory.CreateTempSubdirectory("mtd-skip-").FullName;
    public void Dispose() => Directory.Delete(home, recursive: true);

    internal static ProcessRunResult Respond(ProcessRunRequest request, string fault = "")
    {
        var id = request.Arguments[^1][^11..];
        var path = Path.Combine(request.WorkingDirectory!, ExpertSkipList.Report);
        var line = "youtube " + id;
        var bytes = fault switch
        {
            "empty" => [],
            "encoding" => new byte[] { 0xff, 0x00 },
            "oversize" => new byte[4097],
            "additional" => Encoding.UTF8.GetBytes($"{line}\n{line}\n"),
            "wrong-row" => Encoding.UTF8.GetBytes(line.ToUpperInvariant() + "\n"),
            "no-id" => "youtube \n"u8.ToArray(),
            _ => Encoding.UTF8.GetBytes(line + (fault == "lf" ? "\n" : "\r\n"))
        };
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) file.Write(bytes);
        var video = new
        {
            id = fault == "wrong-id" ? "mtd3o000002" : fault == "missing" ? null : id,
            extractor_key = fault == "provider" ? "Other" : "Youtube",
            availability = fault == "private" ? "unlisted" : "public",
            is_live = fault == "live", live_status = fault == "future" ? "is_upcoming" : "not_live",
            webpage_url = fault == "source" ? Url[..^1] + "2" : request.Arguments[^1],
            _type = fault == "flat" ? "url" : "video", format_id = fault == "unselected" ? null : "18"
        };
        return new(fault == "late-error" ? 1 : 0, [JsonSerializer.Serialize(video),
            fault == "formats" ? "[]" : fault == "unavailable-format" ? "[\"22\"]" : "[\"18\"]"], [], TimeSpan.Zero)
            { OutputTruncated = fault == "truncated" };
    }

    private static ExpertSkipList Create(string home, string fault = "") => new(Path.Combine(home, "profile"),
        (request, _) => Task.FromResult(Respond(request, fault)), folder => folder);

    [Theory]
    [InlineData("empty")]
    [InlineData("oversize")]
    [InlineData("additional")]
    [InlineData("encoding")]
    [InlineData("no-id")]
    [InlineData("wrong-row")]
    [InlineData("wrong-id")]
    [InlineData("missing")]
    [InlineData("provider")]
    [InlineData("source")]
    [InlineData("live")]
    [InlineData("future")]
    [InlineData("private")]
    [InlineData("flat")]
    [InlineData("formats")]
    [InlineData("unavailable-format")]
    [InlineData("unselected")]
    [InlineData("late-error")]
    [InlineData("truncated")]
    public async Task BadOutputCannotSeedTheList(string fault)
    {
        var list = Create(home, fault);
        await Assert.ThrowsAsync<InvalidDataException>(() => list.AddAsync(Url, default));
        Assert.Empty(list.Entries);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(home, "profile", "expert-results")));
    }

    [Fact]
    public async Task InvalidInputAndTwentyFirstItemNeverLaunch()
    {
        var calls = 0;
        var list = new ExpertSkipList(home, (request, _) =>
        {
            calls++;
            Assert.Equal("--", request.Arguments[^2]);
            return Task.FromResult(Respond(request, "lf"));
        }, folder => folder);
        foreach (var url in new[] { Url + "&list=PLabc", Url + "#fragment", "ytsearch:test", "https://youtube.com/@channel",
                     "https://youtube.com/live/" + Id, "https://example.invalid/" + Id, "--force-download-archive " + Url })
            await Assert.ThrowsAsync<ArgumentException>(() => list.AddAsync(url, default));
        Assert.Equal(0, calls);
        Assert.True(await list.AddAsync("https://youtu.be/" + Id, default));
        Assert.True(await list.AddAsync(Url.Replace(Id, Id.ToUpperInvariant()), default));
        Assert.False(await list.AddAsync(Url, default));
        for (var index = 2; index < 20; index++) Assert.True(await list.AddAsync(Url[..^11] + $"{index:00000000000}", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => list.AddAsync(Url[..^1] + "9", default));
        Assert.Equal(21, calls);
        Assert.Equal(20, list.Entries.Length);
        Assert.DoesNotContain(Id, ExpertSkipList.Preview);
    }

    [Fact]
    public async Task LateResponseAfterCancelCannotCommitAndSecondClickCannotStart()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource();
        var list = new ExpertSkipList(home, async (request, _) =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return Respond(request);
        }, folder => folder);
        var pending = list.AddAsync(Url, cancel.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<InvalidOperationException>(() => list.AddAsync(Url, default));
        cancel.Cancel();
        release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Empty(list.Entries);
    }

    [Fact]
    public async Task PinnedReportBlocksReplacementAndPreservesUnexpectedFiles()
    {
        string? foreign = null;
        var list = new ExpertSkipList(home, (request, _) =>
        {
            var path = Path.Combine(request.WorkingDirectory!, ExpertSkipList.Report);
            foreign = Path.Combine(request.WorkingDirectory!, "other");
            File.WriteAllText(foreign, "foreign");
            Assert.ThrowsAny<IOException>(() => File.Move(path, path + ".moved"));
            Assert.ThrowsAny<IOException>(() => Directory.Move(request.WorkingDirectory!, request.WorkingDirectory! + "-moved"));
            return Task.FromResult(Respond(request));
        }, folder => folder);
        Assert.True(await list.AddAsync(Url, default));
        Assert.Equal("foreign", File.ReadAllText(foreign!));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(foreign!)!, ExpertSkipList.Report), "youtube mtd3o000002\r\n");
        var target = Path.Combine(home, "out.txt");
        await Assert.ThrowsAsync<ArgumentException>(() => list.ExportAsync(target, new HashSet<int>(), default));
        await list.ExportAsync(target, new HashSet<int> { 0 }, default);
        await Assert.ThrowsAsync<IOException>(() => list.ExportAsync(target, new HashSet<int> { 0 }, default));
        Assert.Equal("youtube mtd3o000001\r\n", File.ReadAllText(target));
    }

    [Theory]
    [InlineData("target")]
    [InlineData("bytes")]
    [InlineData("replace")]
    [InlineData("hardlink")]
    [InlineData("cancel")]
    public async Task PublishRejectsLastMomentChangesAndConcurrentCommit(string fault)
    {
        var list = Create(home);
        Assert.True(await list.AddAsync(Url, default));
        var target = Path.Combine(home, "out.txt");
        var foreign = Path.Combine(home, "foreign");
        var selected = new HashSet<int> { 0 };
        using var cancel = new CancellationTokenSource();
        const string changed = "youtube mtd3o000002\r\n";
        var reached = false;
        DownloadRecoveryCheckpoint.Observer = point =>
        {
            if (point != DownloadRecoveryPoint.ExpertArchivePublishing) return;
            var stage = Assert.Single(Directory.GetFiles(home, "*.partial"));
            Assert.IsType<InvalidOperationException>(list.ExportAsync(target, selected, default).Exception!.InnerException);
            switch (fault)
            {
                case "target": File.WriteAllText(target, "foreign"); break;
                case "bytes": File.WriteAllText(stage, changed); break;
                case "replace": File.Move(stage, foreign); File.WriteAllText(stage, changed); break;
                case "hardlink": Assert.True(CreateHardLinkW(foreign, stage, IntPtr.Zero)); break;
                case "cancel": cancel.Cancel(); break;
            }
            reached = true;
        };
        try
        {
            var failure = await Record.ExceptionAsync(() => list.ExportAsync(target, selected, cancel.Token));
            Assert.True(reached, failure?.ToString());
            Assert.True(failure is IOException or InvalidDataException or OperationCanceledException);
            if (fault == "target") Assert.Equal("foreign", File.ReadAllText(target));
            else Assert.False(File.Exists(target));
            if (fault is "bytes" or "replace") Assert.Equal(changed, File.ReadAllText(Assert.Single(Directory.GetFiles(home, "*.partial"))));
            if (fault == "hardlink") Assert.Equal("youtube mtd3o000001\r\n", File.ReadAllText(foreign));
        }
        finally { DownloadRecoveryCheckpoint.Observer = null; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string file, string existing, IntPtr security);

    [Theory]
    [InlineData("ExpertArchivePreparing", 0)]
    [InlineData("ExpertArchivePublishing", 21)]
    public async Task CutPrivateOperationDoesNotPublishResumeOrImport(string point, long length)
    {
        var paths = AppPaths.Create(Path.Combine(home, "profile"));
        paths.EnsureCreated();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var child = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "ModernTubeDownloader.Tests.exe"))
        {
            ArgumentList = { "--stage3p-cut", home, point }, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardInput = true
        })!;
        try
        {
            Assert.Equal(point, await child.StandardOutput.ReadLineAsync(limit.Token));
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync(limit.Token);
        }
        finally { if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); } }
        var residual = Assert.Single(Directory.GetFiles(home, length == 0 ? ExpertSkipList.Report : "*.partial", SearchOption.AllDirectories));
        Assert.Equal(length, new FileInfo(residual).Length);
        using var reopened = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            Assert.Empty(new YtDlpExpertService(paths, reopened.Tools).CreateSkipList("2026.12.06").Entries);
            Assert.Empty(reopened.Queue.Snapshot());
            Assert.Empty(reopened.History.Snapshot());
            Assert.Empty(await reopened.Archives.SearchAsync("fixture", "", 10, limit.Token));
            Assert.False(File.Exists(Path.Combine(home, "public.txt")));
            Assert.Equal(length, new FileInfo(residual).Length);
        }
        finally { await reopened.ShutdownAsync(); }
    }

    internal static async Task<int> ChildAsync(string home, string point)
    {
        if (point is not ("ExpertArchivePreparing" or "ExpertArchivePublishing")) return 2;
        DownloadRecoveryCheckpoint.Observer = current =>
        {
            if (current.ToString() != point) return;
            Console.WriteLine(point);
            Console.Out.Flush();
            Console.ReadLine();
        };
        var list = Create(home);
        await list.AddAsync(Url, default);
        await list.ExportAsync(Path.Combine(home, "public.txt"), new HashSet<int> { 0 }, default);
        return 3;
    }
}
