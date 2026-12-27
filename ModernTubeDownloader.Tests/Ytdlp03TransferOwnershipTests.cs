using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using static ModernTubeDownloader.Tests.Stage3JPlaylistJoinTests;

namespace ModernTubeDownloader.Tests;

public sealed class Ytdlp03TransferOwnershipTests
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string file, string existing, IntPtr security);

    [Stage3JMediaFact, Trait("Fixture", "Ytdlp03TransferOwnership")]
    public async Task Ytdlp03TransferNeverAppendsToASharedPrefixEvenWithValidDigestAndEtag()
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), "shared-prefix");
        var work = Directory.CreateDirectory(Path.Combine(home, "origin")).FullName;
        var dest = Directory.CreateDirectory(Path.Combine(home, "output")).FullName;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = limit.Token;
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var data = "first-half|second-half"u8.ToArray();
        var prefix = data[..10];
        var count = 0;
        server.MapGet("/video.mp4", () =>
        {
            Interlocked.Increment(ref count);
            return Results.File(data, "video/mp4", entityTag: new("\"owner\""), enableRangeProcessing: true);
        });
        await server.StartAsync(token);
        var source = new Uri(server.Urls.Single() + "/video.mp4");
        var piece = Guid.NewGuid();
        var foreign = Path.Combine(home, "foreign.mp4");
        await File.WriteAllBytesAsync(foreign, prefix, token);
        Assert.True(CreateHardLinkW(Path.Combine(work, $"{piece:N}.part"), foreign, IntPtr.Zero));
        await File.WriteAllTextAsync(Path.Combine(work, "verified-http.json"), JsonSerializer.Serialize(new
        {
            Schema = 1, SourceSha256 = Hash(Encoding.UTF8.GetBytes(source.AbsoluteUri)), Piece = piece,
            Bytes = prefix.Length, Total = data.Length, ETag = "\"owner\"", PrefixSha256 = Hash(prefix)
        }, JsonDefaults.Options), token);
        var error = await Record.ExceptionAsync(() => new VerifiedHttpTransfer(null).DownloadAsync(source, work, dest, null, token));
        Assert.Equal(prefix, await File.ReadAllBytesAsync(foreign, token));
        Assert.Equal("Transfer.InvalidWorkspace", Assert.IsType<InvalidDataException>(error).Message);
        Assert.Equal(0, count);
        Assert.Empty(Directory.GetFiles(dest));
        static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    [Stage3JMediaTheory, Trait("Fixture", "Ytdlp03TransferOwnership")]
    [InlineData("replace-no-space")]
    [InlineData("replace-hardlink")]
    [InlineData("reuse-hardlink")]
    public async Task Ytdlp03TransferKeepsApprovedAudioAndReceiptOnUnsafeReplacement(string scenario)
    {
        var home = CreateFixture(Stage3JQualification.RequireEvidence(), scenario);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = limit.Token;
        var paths = await MakeProfileAsync(home, token);
        var clips = await GenerateAsync(home, token);
        using var app = AppServices.Create(paths, deferWorkStart: true);
        try
        {
            await app.Tools.Initialization.WaitAsync(token);
            var logger = new NullAppLogger();
            var probe = new ReceiptProbe();
            var storage = new QueueStorageSafety(probe);
            var audio = new WorkingAudioPreparation(paths, new FfmpegService(new AsyncProcessRunner(logger), app.Tools, logger), storage);
            var item = new DownloadQueueItem { VideoId = "clip", SourceUrl = "https://example.test/clip.mp4" };
            var session = Directory.CreateDirectory(Path.Combine(home, "work", "sessions", item.JobSessionId.ToString("N"))).FullName;
            var first = await audio.ReadAsync(item, session, token);
            var previous = await audio.PrepareAsync(first, home, YtDlpWorkingAudioMode.Rebuild, null, _ => Task.FromResult(clips[21]), _ => { }, token);
            var ready = await audio.ReadAsync(item, session, token);
            var approved = await File.ReadAllBytesAsync(previous.AudioPath, token);
            var alias = Path.Combine(home, "foreign.m4a");
            if (scenario == "replace-no-space") probe.BlockReceipt = true;
            else Assert.True(CreateHardLinkW(alias, previous.AudioPath, IntPtr.Zero));
            var mode = scenario == "reuse-hardlink" ? YtDlpWorkingAudioMode.ReuseVerified : YtDlpWorkingAudioMode.Rebuild;
            var failure = await Record.ExceptionAsync(() => audio.PrepareAsync(ready, home, mode, null,
                _ => throw new InvalidOperationException("Unexpected network request"), _ => { }, token));
            Assert.Equal(ready, await audio.ReadAsync(item, session, token));
            Assert.Equal(approved, await File.ReadAllBytesAsync(previous.AudioPath, token));
            if (probe.BlockReceipt)
            {
                Assert.NotNull(failure);
                Assert.Equal(StorageFailureKind.InsufficientSpace, storage.State.Kind);
            }
            else
            {
                Assert.Equal("MediaOptions.WorkingAudioChanged", Assert.IsType<InvalidDataException>(failure).Message);
                Assert.Equal(approved, await File.ReadAllBytesAsync(alias, token));
            }
        }
        finally { await app.ShutdownAsync(); }
    }

    private sealed class ReceiptProbe : IQueueStorageProbe
    {
        internal bool BlockReceipt;
        public long? AvailableBytes(string directory) => BlockReceipt &&
            Path.GetFileName(Path.GetDirectoryName(directory)) == "profile" ? 0 : long.MaxValue;
        public Task CheckWritableAsync(IEnumerable<string> directories, CancellationToken token) => Task.CompletedTask;
    }
}
