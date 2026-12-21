using System.Text;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;
using static ModernTubeDownloader.Services.ExpertPageCapture;

namespace ModernTubeDownloader.Tests;

[Trait("Fixture", "Stage3V")]
public sealed class Stage3VPolicyTests
{
    private const string Frame = "[generic] Dumping request to https://example.invalid/page?q=private\r\n";
    private static string Record(int length) => Frame + Convert.ToBase64String(new byte[length]) + "\r\n";
    private static ExpertPageCapture Parse(string text, int exit = 0, string errors = "") =>
        Read(new(exit, [text], [errors], TimeSpan.Zero));

    [Fact]
    public void SplitLinesAreReassembledWithoutJoiningPipesOrInterpretingBytes()
    {
        var bytes = Encoding.UTF8.GetBytes("\0\u001b\\日本<script>" + Frame).Append((byte)255).ToArray();
        var output = "[info] note\r\n" + Frame + Convert.ToBase64String(bytes) + "\r\n";
        var capture = Read(new(0, output.Select(c => c.ToString()).ToArray(), ["warning: masked"], TimeSpan.Zero));
        var page = Assert.Single(capture.Pages);
        Assert.True(page.Bytes.SequenceEqual(bytes));
        Assert.StartsWith("\\x00\\x1b\\x5c", page.View(0));
        Assert.DoesNotContain("private", page.ToString());
        Assert.Equal(PageOutcome.Empty, Parse("").Outcome);
        Assert.Equal(PageOutcome.Empty, Parse("[info] no records\n").Outcome);
        Assert.Equal(PageOutcome.Incomplete, Parse(Frame).Outcome);
        Assert.Equal(PageOutcome.Incomplete, Parse(Frame + "YQ==").Outcome);
        Assert.Equal(PageOutcome.Incomplete, Parse(Frame + "YQ=\n").Outcome);
        Assert.Equal(PageOutcome.Ambiguous, Parse(Frame, errors: "YQ==\r\n").Outcome);
        Assert.Equal(PageOutcome.Ambiguous, Parse("", errors: Record(3)).Outcome);
        var failure = Parse(Record(1), 7, "ERROR_3V_PRIVATE");
        Assert.Empty(failure.Pages);
        Assert.Equal(7, failure.Exit);
        Assert.Equal(PageOutcome.Failed, failure.Outcome);
        Assert.DoesNotContain("PRIVATE", failure.ToString());
        Assert.Equal(PageOutcome.Limit, Read(new(0, [Record(1)], [], TimeSpan.Zero) { OutputTruncated = true }).Outcome);
    }

    [Theory]
    [InlineData("YQ==\n")]
    [InlineData("prefix " + Frame + "YQ==\n")]
    [InlineData(Frame + "YR==\n")]
    [InlineData(Frame + "===!\n")]
    [InlineData(Frame + "A=AA\n")]
    [InlineData(Frame + "A AA\n")]
    [InlineData(Frame + Frame + "YQ==\n")]
    [InlineData(Frame + "YQ==\rYQ==\n")]
    [InlineData("[generic] Dumping request to file:///data\nYQ==\n")]
    public void UnframedOrBrokenRecordsInvalidateTheEntireBatch(string suffix)
    {
        var capture = Parse(Record(2) + suffix);
        Assert.Empty(capture.Pages);
        Assert.Equal(PageOutcome.Ambiguous, capture.Outcome);
    }

    [Fact]
    public void ExactLimitsAndFirstByteOrRecordOver()
    {
        var full = Record(PageLimit) + Record(TotalLimit - PageLimit);
        var exact = full + new string('!', StreamLimit - full.Length - 1) + "\n";
        var errors = new string('!', StreamLimit);
        Assert.Equal(TotalLimit, Parse(exact, errors: errors).Pages.Sum(p => p.Length));
        Assert.Equal(PageOutcome.Limit, Parse(exact + "\n").Outcome);
        Assert.Equal(PageOutcome.Limit, Parse(exact, errors: errors + "!").Outcome);
        Assert.Equal(PageOutcome.Limit, Parse(Record(PageLimit + 1)).Outcome);
        Assert.Equal(PageOutcome.Limit, Parse(full + Record(1)).Outcome);
        var many = string.Concat(Enumerable.Repeat(Record(1), CountLimit));
        Assert.Equal(16, Parse(many).Pages.Count);
        Assert.Equal(PageOutcome.Limit, Parse(many + Record(1)).Outcome);
    }

    [Fact]
    public void IsolatedSourceAndResources()
    {
        Assert.True(YtDlpExpertService.IsPageSource("https://example.invalid/abc?q=1"));
        foreach (var address in new[] { "https://@example.invalid", "http://u:p@example.invalid/",
            "https://example.invalid/playlist", "https://example.invalid/watch?%6cist=ab", "file:///test",
            "https://example.invalid/x\r\n--exec", "https://example.invalid/1.MP4?test", "https://example.invalid/x.mpd",
            "https://example.invalid/a https://example.invalid/b", "--dump-pages", "https://example.invalid/" + new string('x', 4096) })
            Assert.False(YtDlpExpertService.IsPageSource(address));
        var catalog = new LocalizationService("en");
        var keys = catalog.GetKeys("en").Where(k => k.StartsWith("Pages.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(16, keys.Length);
        Assert.Equal(16, catalog.AvailableLanguages.Count());
        foreach (var language in catalog.AvailableLanguages)
            Assert.All(keys, key => Assert.True(catalog.GetResources(language).TryGetValue(key, out var value) &&
                !string.IsNullOrWhiteSpace(value), $"{language} {key}"));
    }
}

public sealed partial class ExperiencePresentationTests
{
    [VerificationTheory, Trait("Fixture", "Stage3VIntegrity")]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public async Task PrivatePipeBoundWithoutLineEnding(int output, int error)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var code = $"import sys; sys.stdout.write('!'*{StreamLimit + output}); sys.stderr.write('!'*{StreamLimit + error})";
        var result = await new AsyncProcessRunner(new NullAppLogger()).RunAsync(
            new(RouteLab.Env("MTD_3U_PY"), ["-I", "-B", "-c", code])
            { CaptureCharactersPerStream = StreamLimit, StopOnCaptureLimit = true }, limit.Token);
        Assert.Equal(StreamLimit, result.StandardOutputText.Length);
        if (output == 0) Assert.Equal(StreamLimit, result.StandardErrorText.Length);
        Assert.Equal(output + error == 1, result.OutputTruncated);
        Assert.Equal(result.OutputTruncated ? PageOutcome.Limit : PageOutcome.Incomplete, Read(result).Outcome);
    }

    private sealed class PageFault(bool timeout) : IProcessRunner
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string? FileName;
        public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Started.SetResult();
            if (timeout) await Task.Delay(Timeout.Infinite, token);
            FileName = Path.Combine(request.WorkingDirectory!, "NAME_3V_PRIVATE.dump");
            await File.WriteAllTextAsync(FileName, "unexpected-test-file", token);
            return new(0, ["[generic] Dumping request to https://example.invalid/\nYQ==\n"], [], TimeSpan.Zero);
        }
    }

    [VerificationTheory, Trait("Fixture", "Stage3VIntegrity")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrivateDeadlineAndWorkspaceIntegrity(bool timeout)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "fault");
        var paths = await MakeProfileAsync(home, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var clock = new DeadlineTestClock();
            var process = new PageFault(timeout);
            var service = new YtDlpExpertService(paths, app.Tools, clock: clock, pageRunner: process);
            var pending = service.CapturePagesAsync("https://example.invalid/", app.Tools.YtDlp.InstalledVersion!, token);
            await process.Started.Task.WaitAsync(token);
            if (timeout)
            {
                clock.Advance(TimeSpan.FromSeconds(44));
                Assert.False(pending.IsCompleted);
                clock.Advance(TimeSpan.FromSeconds(1));
            }
            var result = await pending.WaitAsync(token);
            Assert.Equal(timeout ? PageOutcome.Timeout : PageOutcome.Unexpected, result.Outcome);
            Assert.Empty(result.Pages);
            Assert.DoesNotContain("NAME_3V_PRIVATE", result.ToString());
            if (!timeout)
            {
                Assert.Equal("unexpected-test-file", File.ReadAllText(process.FileName!));
                File.Delete(process.FileName!);
            }
            ExpertPage[] pages = [new(1, [1])];
            Assert.Throws<InvalidOperationException>(() => service.ReviewPageFolder(paths.RootDirectory, pages));
            var folder = Directory.CreateDirectory(Path.Combine(home, "review")).FullName;
            var plan = service.ReviewPageFolder(folder, pages);
            Directory.Move(folder, Path.Combine(home, "original"));
            Directory.CreateDirectory(folder);
            Assert.False(Assert.Single(plan.Save(token)).Created);
            Assert.Empty(Directory.GetFileSystemEntries(folder));
            var target = Path.Combine(folder, pages[0].FileName);
            File.WriteAllText(target, "previous");
            var collision = service.ReviewPageFolder(folder, pages);
            File.Delete(target);
            Assert.False(Assert.Single(collision.Save(token)).Created);
            Assert.Empty(Directory.GetFileSystemEntries(folder));
        }
        finally { await app.ShutdownAsync(); }
    }
}
