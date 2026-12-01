using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Fact]
    public async Task MediaVerificationUsesVerifiedFakeToolAndPersistsOnlyBoundedResults()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        var root = services.Paths.RootDirectory;
        var normal = await Record("fake-normal.mp4");
        var verified = await services.MediaVerification.VerifyAsync(normal, default);
        Assert.NotNull(verified);
        Assert.Equal(MediaVerificationStatus.Verified, verified.Status);
        Assert.Equal("8.0-test", verified.ToolVersion);
        Assert.Equal(0, verified.ExitCode);
        Assert.True(verified.HasAudio && verified.HasVideo);
        Assert.Equal(2, verified.DurationSeconds);
        var saved = new HistoryService(services.Paths, new NullAppLogger());
        await saved.LoadAsync();
        var reopened = Assert.Single(saved.Snapshot());
        Assert.Equal("Completed", reopened.Status);
        Assert.Equal(verified, reopened.Verification);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(normal.FinalPath));

        foreach (var (name, code) in new[]
        {
            ("fake-overflow.mp4", MediaVerificationCode.OutputLimit),
            ("fake-corrupt.mp4", MediaVerificationCode.ProbeFailed),
            ("fake-json.mp4", MediaVerificationCode.InvalidOutput),
            ("fake-empty.mp4", MediaVerificationCode.NoStreams),
            ("fake-container.mkv", MediaVerificationCode.ContainerMismatch),
            ("fake-part.mp4.part", MediaVerificationCode.UnsupportedFile)
        })
        {
            var row = await Record(name);
            Assert.Equal(code, (await services.MediaVerification.VerifyAsync(row, default))?.Code);
        }
        var missing = await Record("fake-missing.mp4");
        File.Delete(missing.FinalPath);
        Assert.Equal(MediaVerificationCode.FileMissing, (await services.MediaVerification.VerifyAsync(missing, default))?.Code);
        var timeout = await Record("fake-timeout.mp4");
        var ffmpeg = new FfmpegService(new AsyncProcessRunner(new NullAppLogger()), services.Tools, new NullAppLogger());
        var timedOut = await ffmpeg.VerifyFinalizedFileAsync(timeout.FinalPath, 3, 2, TimeSpan.FromMilliseconds(350), default);
        Assert.Equal(MediaVerificationCode.Timeout, timedOut.Code);
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => services.MediaVerification.VerifyAsync(timeout, stop.Token));
        Assert.Null(services.History.Find(timeout.QueueItemId)?.Verification);
        services.Settings.Current.CustomFfprobePath = Path.Combine(root, "unavailable-probe.exe");
        await services.Tools.ReconfigureAsync();
        Assert.Equal(MediaVerificationCode.ToolUnavailable, (await services.MediaVerification.VerifyAsync(normal, default))?.Code);
        Assert.All(services.History.Snapshot(), row => Assert.Equal("Completed", row.Status));
        await services.ShutdownAsync();

        async Task<DownloadHistoryEntry> Record(string name)
        {
            var path = Path.Combine(root, name);
            await File.WriteAllBytesAsync(path, [1, 2, 3]);
            var row = TestRow(path);
            await services.History.AddAsync(row);
            return row;
        }
    }

    [Fact]
    public async Task MediaVerificationDoesNotBlockHistoryAddAndDeclinesAChangedReference()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        var logger = new NullAppLogger();
        var history = new HistoryService(services.Paths, logger);
        var settings = new SettingsService(services.Paths, logger);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var invoked = 0;
        using var verifier = new MediaVerificationService(history, settings, logger, async (_, _, token) =>
        {
            Interlocked.Increment(ref invoked);
            gate.TrySetResult();
            await release.Task.WaitAsync(token);
            return new(MediaVerificationStatus.Verified, MediaVerificationCode.Recognized, DateTimeOffset.UtcNow);
        });
        var root = services.Paths.RootDirectory;
        await history.AddAsync(TestRow(Path.Combine(root, "unchanged.mp4")));
        Assert.Equal(0, invoked);
        settings.Current.AutoVerifyCompletedMedia = true;
        var partial = TestRow(Path.Combine(root, "unfinalized.mp4")) with { WasPartial = true };
        await history.AddAsync(partial);
        var row = TestRow(Path.Combine(root, "selected.mp4"));
        await history.AddAsync(row).WaitAsync(TimeSpan.FromSeconds(5));
        await gate.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var moved = Path.Combine(root, "moved.mp4");
        await history.RelocatePathsAsync(new Dictionary<string, string> { [row.FinalPath] = moved });
        release.SetResult();
        Assert.Null(await verifier.VerifyAsync(row, default));
        await verifier.StopAsync();
        Assert.Equal(1, invoked);
        Assert.Equal(moved, history.Find(row.QueueItemId)?.FinalPath);
        Assert.Null(history.Find(row.QueueItemId)?.Verification);
        Assert.Null(history.Find(partial.QueueItemId)?.Verification);
        await services.ShutdownAsync();
    }

    [LocalFfprobeFact]
    public async Task MediaVerificationRecognizesRealWavAndRejectsAnInvalidWav()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark, ffmpegExecutable: Environment.GetEnvironmentVariable(LocalFfprobeFact.PathVariable));
        var good = Path.Combine(services.Paths.RootDirectory, "sample.wav");
        const int payloadBytes = 16_000;
        using (var stream = File.Create(good))
        using (var wav = new BinaryWriter(stream))
        {
            wav.Write("RIFF"u8);
            wav.Write(payloadBytes + 36);
            wav.Write("WAVEfmt "u8);
            wav.Write(16); // PCM format section
            wav.Write((short)1);
            wav.Write((short)1);
            wav.Write(8000);
            wav.Write(16_000);
            wav.Write((short)2);
            wav.Write((short)16);
            wav.Write("data"u8);
            wav.Write(payloadBytes);
            wav.Write(new byte[payloadBytes]);
        }
        var row = TestRow(good) with { FileSizeBytes = payloadBytes + 44, DurationSeconds = 1 };
        await services.History.AddAsync(row);
        var valid = await services.MediaVerification.VerifyAsync(row, default);
        Assert.NotNull(valid);
        Assert.Equal(MediaVerificationStatus.Verified, valid.Status);
        Assert.Equal(1d, valid.DurationSeconds);
        Assert.False(valid.HasVideo);
        Assert.True(valid.HasAudio);
        Assert.NotNull(valid.ToolVersion);
        Assert.Equal(payloadBytes + 44, new FileInfo(good).Length);

        var invalid = Path.Combine(services.Paths.RootDirectory, "invalid.wav");
        await File.WriteAllBytesAsync(invalid, [1, 2, 3]);
        row = TestRow(invalid);
        await services.History.AddAsync(row);
        Assert.Equal(MediaVerificationCode.ProbeFailed, (await services.MediaVerification.VerifyAsync(row, default))?.Code);
        await services.ShutdownAsync();
    }

    private sealed class LocalFfprobeFact : FactAttribute
    {
        internal const string PathVariable = "MTD_STAGE6A2_FFMPEG_EXE";
        public LocalFfprobeFact()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(PathVariable)))
                Skip = "This isolated smoke requires a paired local FFmpeg and FFprobe installation.";
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MediaVerificationRendersAnIndependentResultInBothShells(bool modern)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Localization.SetLanguage("pl");
        var path = Path.Combine(services.Paths.RootDirectory, "fake-normal.mp4");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        var row = TestRow(path);
        await services.History.AddAsync(row);
        using (var host = ModernFormsTestHost.Create())
        {
            services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
            services.Appearance.Initialize();
            using var owner = new Form();
            var parent = host.Show(owner, 1280, 900);
            using var form = new MediaVerificationForm(services, row);
            var modal = host.ShowDialog(form, parent, new TestViewport(700, 460));
            var surface = form.Controls.OfType<Panel>().Single();
            Assert.False(Find<CheckBox>(surface, "MediaVerifyAutomatic").Checked);
            Click(host, surface, "MediaVerifyStart");
            Pump(host, () => Find<Label>(surface, "MediaVerifyResult").Text.Contains("8.0-test", StringComparison.Ordinal));
            Assert.Contains(services.Localization["MediaVerification.Verified"], Find<Label>(surface, "MediaVerifyResult").Text);
            if (Environment.GetEnvironmentVariable("MTD_STAGE6A2_EVIDENCE") is { Length: > 0 } evidence)
            {
                Directory.CreateDirectory(evidence);
                using var capture = modal.CaptureRenderedSnapshot();
                File.WriteAllBytes(Path.Combine(evidence, $"media-verification-{(modern ? "modern" : "classic")}.png"), capture.EncodePng());
            }
            Ui(host, form.Close);
            Pump(host, () => modal.IsClosed);
            host.Dispatcher.ThrowUnhandledExceptions();
        }
        await services.ShutdownAsync();
    }

    private static DownloadHistoryEntry TestRow(string path) => new(Guid.NewGuid(), "Synthetic media", "https://example.test/media",
        "fake", "Test channel", "Best", path, DateTimeOffset.UtcNow, "Completed", FileSizeBytes: 3, DurationSeconds: 2);
}
