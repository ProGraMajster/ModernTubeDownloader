using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class ProcessOutputRetentionTests
{
    [Fact]
    public async Task ProcessRunnerDrainsParallelOutputAndKeepsProgressAndTerminalFailure()
    {
        var runner = new AsyncProcessRunner(new NullAppLogger());
        var runs = Enumerable.Range(0, 3).Select(async _ =>
        {
            long callbacks = 0;
            string? last = null;
            var result = await runner.RunAsync(new(CoreTests.FakeToolPath(), ["--output-burst", "20000", "1000000"],
                StandardOutputLine: line => { callbacks++; last = line; })).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(7, result.ExitCode);
            Assert.Equal(20_001, callbacks);
            Assert.Equal("FINAL|synthetic.mp4", last);
            Assert.Empty(result.StandardOutput);
            Assert.Equal(20_002, result.OutputRecordsRead);
            Assert.Equal(20_002, result.ErrorRecordsRead);
            Assert.Equal(2, result.OversizedRecords);
            Assert.InRange(result.StandardError.Count, 1, 256);
            Assert.InRange(result.StandardError.Sum(line => line.Length), 1, 32 * 1024);
            Assert.Equal("ERROR: HTTP Error 429", result.StandardError[^1]);
            Assert.True(result.OutputTruncated);
            var failure = DownloadFailureClassifier.Classify(new ExternalProcessException("tool failure", result), DownloadStatus.DownloadingVideo);
            Assert.Equal(429, failure.HttpStatus);
        });
        await Task.WhenAll(runs);
    }

    [Fact]
    public async Task ProcessRunnerCancelsDuringLargeConcurrentOutput()
    {
        using var cancel = new CancellationTokenSource();
        var runner = new AsyncProcessRunner(new NullAppLogger());
        var sawOutput = false;
        var run = runner.RunAsync(new(CoreTests.FakeToolPath(), ["--output-burst", "1000000", "8000000"],
            StandardOutputLine: _ =>
            {
                if (!sawOutput) { sawOutput = true; cancel.Cancel(); }
            }), cancel.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(sawOutput);
    }

    [Fact]
    public async Task ProcessRunnerReturnsIntactStructuredRecordsOrAnExplicitLimitError()
    {
        var runner = new AsyncProcessRunner(new NullAppLogger());
        var intact = await runner.RunAsync(new ProcessRunRequest(CoreTests.FakeToolPath(), ["--output-json", "131072", "1"])
        { OutputMode = ProcessOutputMode.Structured });
        Assert.True(intact.IsSuccess);
        using var json = System.Text.Json.JsonDocument.Parse(Assert.Single(intact.StandardOutput));
        Assert.Equal(131072, json.RootElement.GetProperty("value").GetString()!.Length);
        var overflow = await Assert.ThrowsAsync<InvalidDataException>(() =>
            runner.RunAsync(new ProcessRunRequest(CoreTests.FakeToolPath(), ["--output-json", "1", "17000"])
            { OutputMode = ProcessOutputMode.Structured }));
        Assert.Contains("output limit", overflow.Message, StringComparison.Ordinal);
    }
}
