using System.Threading.Channels;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal sealed class MediaVerificationService : IDisposable
{
    private readonly HistoryService history;
    private readonly SettingsService settings;
    private readonly IAppLogger logger;
    private readonly Func<DownloadHistoryEntry, TimeSpan, CancellationToken, Task<MediaVerification>> probe;
    private readonly Channel<DownloadHistoryEntry> pending = Channel.CreateBounded<DownloadHistoryEntry>(16);
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim processGate = new(1, 1);
    private readonly object sync = new();
    private Task? automatic;
    private bool stopping;

    internal MediaVerificationService(HistoryService history, SettingsService settings, IAppLogger logger,
        Func<DownloadHistoryEntry, TimeSpan, CancellationToken, Task<MediaVerification>> probe)
    {
        this.history = history;
        this.settings = settings;
        this.logger = logger;
        this.probe = probe;
        history.Recorded += OnRecorded;
    }

    internal static bool Eligible(DownloadHistoryEntry? row) =>
        row is { Status: "Completed", WasPartial: false } && !string.IsNullOrWhiteSpace(row.FinalPath);

    internal static bool IsSameFile(DownloadHistoryEntry current, DownloadHistoryEntry expected) =>
        Eligible(current) && current.CompletedAt == expected.CompletedAt &&
        current.FileSizeBytes == expected.FileSizeBytes && current.DurationSeconds == expected.DurationSeconds &&
        string.Equals(current.FinalPath, expected.FinalPath, StringComparison.OrdinalIgnoreCase);

    internal async Task<MediaVerification?> VerifyAsync(DownloadHistoryEntry expected, CancellationToken token)
    {
        CancellationTokenSource request;
        lock (sync)
        {
            if (stopping) return null;
            request = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        }
        using (request)
        {
            var ct = request.Token;
            await processGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var current = history.Find(expected.QueueItemId, expected.LivePartIndex);
                if (current is null || !IsSameFile(current, expected)) return null;
                var summary = await Task.Run(() => probe(current, TimeSpan.FromSeconds(15), ct), ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                return await history.UpdateVerificationAsync(expected, summary, ct).ConfigureAwait(false) ? summary : null;
            }
            finally { processGate.Release(); }
        }
    }

    private void OnRecorded(DownloadHistoryEntry row)
    {
        if (!settings.Current.AutoVerifyCompletedMedia || !Eligible(row)) return;
        lock (sync)
        {
            if (stopping) return;
            if (pending.Writer.TryWrite(row)) automatic ??= Task.Run(ProcessNewFilesAsync);
            else logger.Event(new(DiagnosticModule.History, DiagnosticStage.Verify, DiagnosticOutcome.Skipped));
        }
    }

    private async Task ProcessNewFilesAsync()
    {
        var token = lifetime.Token;
        try
        {
            await foreach (var row in pending.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                if (!settings.Current.AutoVerifyCompletedMedia) continue;
                try { await VerifyAsync(row, token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception error) { logger.Error("Automatic media verification could not save its result.", error); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    internal async Task StopAsync()
    {
        Dispose();
        Task? running;
        lock (sync) running = automatic;
        if (running is not null) await running.ConfigureAwait(false);
        // Shutdown also waits for a manual operation to release its verified tool lease.
        await processGate.WaitAsync().ConfigureAwait(false);
        processGate.Release();
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (stopping) return;
            stopping = true;
            history.Recorded -= OnRecorded;
            pending.Writer.TryComplete();
        }
        lifetime.Cancel();
    }
}
