using System.Text.Json;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Services;

internal delegate Task<SavedListPage> SavedListReader(string url, IReadOnlyList<SavedListItem> prefix,
    int count, CancellationToken token);

internal sealed partial class SavedListService(AppPaths paths, SettingsService settings, DownloadPresetLibrary presets,
    DownloadQueueService queue, HistoryService history, DownloadArchiveService archives, BatchImportService batch,
    IAppLogger logger, SavedListReader readPage, TimeProvider clock, Func<double> jitter,
    Func<string, CancellationToken, Task<bool>>? verifyVod = null) : IDisposable
{
    internal SavedListService(AppServices app, YtDlpProcessRunner runner, SavedListReader? reader = null) : this(app.Paths, app.Settings, app.DownloadPresets,
        app.Queue, app.History, app.Archives, app.Batch, app.Logger,
        reader ?? ((url, prefix, count, token) => SavedListDiscovery.ReadAsync(app, runner, url, prefix, count, token)),
        TimeProvider.System, Random.Shared.NextDouble,
        reader is null ? (id, token) => SavedListDiscovery.VerifyPublicAsync(runner, id, token) : null) { }

    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim wake = new(0, 1);
    private readonly object sync = new();
    private (Guid Id, CancellationTokenSource Cancellation)? active;
    private Task? worker;

    internal event Action<SavedListSource, int>? Notified;

    private sealed class Lease(SemaphoreSlim semaphore, Action? onRelease = null) : IDisposable
    {
        private int released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) != 0) return;
            semaphore.Release();
            onRelease?.Invoke();
        }
    }

    private async Task<IDisposable> EnterAsync(CancellationToken token, Action? onRelease = null)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        if (!stop.IsCancellationRequested) return new Lease(gate, onRelease);
        gate.Release();
        throw new OperationCanceledException(stop.Token);
    }

    internal Task<IDisposable> SuspendAsync(CancellationToken token = default)
    {
        Cancel(null);
        return EnterAsync(token, Wake);
    }

    private void Cancel(Guid? id)
    {
        lock (sync)
            if (active is { } scan && (id is null || scan.Id == id)) scan.Cancellation.Cancel();
    }

    internal Task<SavedListReview> RefreshAsync(Guid id, CancellationToken token = default) =>
        Task.Run(async () => await ScanAsync(id, false, token).ConfigureAwait(false)
            ?? throw new InvalidDataException(Invalid), token);

    private async Task<SavedListReview?> ScanAsync(Guid id, bool scheduled, CancellationToken token)
    {
        using var hold = await EnterAsync(token).ConfigureAwait(false);
        var document = await ReadDocumentAsync(paths, token).ConfigureAwait(false);
        var source = document.Sources.SingleOrDefault(value => value.Id == id);
        var now = clock.GetUtcNow();
        if (scheduled && (source is not { IsWatching: true } || source.NextAttempt > now)) return null;
        if (source is null) throw new InvalidDataException(Invalid);
        if (source.RetryAfter > now) return await ReviewCoreAsync(source, token).ConfigureAwait(false);
        if (scheduled && (queue.IsReadOnly || queue.Storage.State.IsBlocked || history.LoadFailed || settings.LoadFailed))
            return null;

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, token);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(source.Options.TimeoutSeconds));
        lock (sync) active = (id, cancel);
        try
        {
            var updated = await DiscoverAsync(source, cancel.Token, timeout.Token).ConfigureAwait(false);
            SavedListReview? review = null;
            if (updated.Status is SavedListStatus.Complete or SavedListStatus.Baseline)
            {
                try
                {
                    review = await ReviewCoreAsync(updated, timeout.Token).ConfigureAwait(false);
                    timeout.Token.ThrowIfCancellationRequested();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
                    InvalidOperationException or ArgumentException or JsonException or OperationCanceledException)
                {
                    // A scan is complete only once local evidence has been read.
                    // Preserve the diff against the previous snapshot for retry.
                    var status = cancel.IsCancellationRequested ? SavedListStatus.Cancelled :
                        ex is OperationCanceledException ? SavedListStatus.TimedOut : SavedListStatus.Failed;
                    updated = Schedule(source, status, Math.Min(source.Failures + 1, 16), null);
                    review = new(updated, []);
                }
            }
            // Commit the observation before any side effects. An interruption may
            // leave a discovered row for manual review but cannot replay a backfill.
            await CommitAsync(document, updated, CancellationToken.None).ConfigureAwait(false);
            if (!scheduled) Wake();
            cancel.Token.ThrowIfCancellationRequested();
            if (scheduled && updated.Status != SavedListStatus.Complete) return new(updated, []);
            review ??= await ReviewCoreAsync(updated, timeout.IsCancellationRequested ? cancel.Token : timeout.Token)
                .ConfigureAwait(false);
            if (scheduled && updated.Status == SavedListStatus.Complete)
            {
                if (updated.Options.AutoAdd && !timeout.IsCancellationRequested)
                {
                    try { await EnqueueAsync(review, timeout.Token).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException or
                        InvalidOperationException or UnauthorizedAccessException or OperationCanceledException or
                        SavedListProviderException or JsonException or ExternalProcessException or System.ComponentModel.Win32Exception)
                    {
                        logger.Warning("Saved list admission was not completed. Review the saved items manually.");
                        var problem = ex as SavedListProviderException;
                        var status = problem?.Status ?? (ex is OperationCanceledException ?
                            SavedListStatus.TimedOut : SavedListStatus.Failed);
                        updated = Schedule(updated, status, Math.Min(source.Failures + 1, 16), problem?.Wait);
                        await CommitAsync(document, updated, CancellationToken.None).ConfigureAwait(false);
                        review = review with { Source = updated };
                    }
                }
                cancel.Token.ThrowIfCancellationRequested();
                var changes = review.Rows.Count(row => (row.Change & ~(SavedListChange.Unavailable | SavedListChange.Ambiguous)) != 0 ||
                    row.Change.HasFlag(SavedListChange.Unavailable) && row.PreviousPosition is { } previous &&
                    !updated.Previous![previous - 1].Unavailable);
                if (changes > 0) Notified?.Invoke(updated, changes);
            }
            return review;
        }
        finally { lock (sync) active = null; }
    }

    private async Task<SavedListSource> DiscoverAsync(SavedListSource source, CancellationToken caller, CancellationToken token)
    {
        // Re-evaluate the head after overflow. A complete new snapshot can
        // become available later if the provider list becomes smaller.
        var prefix = new List<SavedListItem>(source.Lookahead is not null &&
            source.Pending is { Length: < MaximumItems } partial ? partial : []);
        var total = prefix.Count > 0 ? source.ExpectedCount : null;
        var lookahead = prefix.Count > 0 ? source.Lookahead : null;
        var budget = source.Options.MaxItems;
        var status = SavedListStatus.Partial;
        var title = source.Title;
        TimeSpan? wait = null;
        try
        {
            while (budget > 0 && prefix.Count < MaximumItems)
            {
                token.ThrowIfCancellationRequested();
                var count = Math.Min(Math.Min(SavedListDiscovery.PageSize, budget), MaximumItems - prefix.Count);
                var page = await readPage(source.Url, prefix, count, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var size = prefix.Count + page.Items.Length;
                if (page.Items.Length > count || page.More && page.Items.Length != count ||
                    page.More != (page.Lookahead is not null) ||
                    lookahead is not null && page.Items.FirstOrDefault() != lookahead ||
                    !page.More && (total ?? page.Total) is null ||
                    total.HasValue && page.Total.HasValue && total != page.Total ||
                    (total ?? page.Total) is { } expected && (page.More ? expected <= size : expected != size))
                    throw new SavedListProviderException(SavedListStatus.Partial);
                total ??= page.Total;
                lookahead = page.Lookahead;
                title = page.Title;
                prefix.AddRange(page.Items);
                budget -= page.Items.Length;
                if (!page.More)
                {
                    status = source.HasBaseline ? SavedListStatus.Complete : SavedListStatus.Baseline;
                    break;
                }
            }
        }
        catch (SavedListProviderException ex)
        {
            status = ex.Status;
            wait = ex.Wait;
            if (status == SavedListStatus.Partial) { prefix.Clear(); total = null; }
        }
        catch (OperationCanceledException) { status = caller.IsCancellationRequested ? SavedListStatus.Cancelled : SavedListStatus.TimedOut; }
        catch (TimeoutException) { status = SavedListStatus.TimedOut; }
        catch (HttpRequestException) { status = SavedListStatus.Offline; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException or
            InvalidOperationException or ExternalProcessException or System.ComponentModel.Win32Exception)
        { status = SavedListStatus.Failed; }

        var complete = status is SavedListStatus.Baseline or SavedListStatus.Complete;
        var failures = complete || status == SavedListStatus.Partial && prefix.Count > 0 ? 0 : Math.Min(16, 1 + source.Failures);
        var result = Schedule(source, status, failures, wait) with { Pending = null, Lookahead = null, ExpectedCount = null };
        if (!complete)
        {
            // A list longer than the hard bound cannot be accepted by splitting
            // it into separate baselines. Start over on the next explicit try.
            return prefix.Count == 0 ? result : result with { Pending = prefix.ToArray(), Lookahead = lookahead, ExpectedCount = total };
        }

        var seen = source.Seen.ToHashSet(StringComparer.Ordinal);
        var previous = source.Current?.Select(row => row.MediaId).ToHashSet(StringComparer.Ordinal) ?? [];
        var returned = prefix.Select(row => row.MediaId).Where(id => seen.Contains(id) && !previous.Contains(id)).Distinct().ToArray();
        foreach (var item in prefix)
            if (seen.Count < MaximumSeen) seen.Add(item.MediaId);
        return result with
        {
            Title = title, Current = prefix.ToArray(), Previous = source.Current, Seen = seen.ToArray(), Returned = returned
        };
    }

    private SavedListSource Schedule(SavedListSource source, SavedListStatus status, int failures, TimeSpan? wait)
    {
        var now = clock.GetUtcNow();
        var interval = TimeSpan.FromMinutes(source.Options.IntervalMinutes);
        var delay = failures == 0 ? interval : TimeSpan.FromMinutes(Math.Min(7 * 24 * 60,
            interval.TotalMinutes * Math.Pow(2, Math.Min(failures - 1, 10)) * (1 + jitter() * .25)));
        if (wait > delay) delay = wait.Value;
        var next = delay > DateTimeOffset.MaxValue - now ? DateTimeOffset.MaxValue : now + delay;
        return source with
        {
            Revision = Guid.NewGuid(), Status = status, Failures = failures, LastAttempt = now,
            RetryAfter = status is SavedListStatus.RateLimited or SavedListStatus.Unavailable ? next : null,
            NextAttempt = source.IsWatching ? next : null
        };
    }

    private async Task EnqueueAsync(SavedListReview review, CancellationToken token)
    {
        var source = review.Source;
        var options = source.Options;
        bool Authorized() => !queue.IsPaused && !settings.LoadFailed && !history.LoadFailed &&
            !settings.Current.LegacyArguments.IsActive && !token.IsCancellationRequested;
        if (!Authorized()) return;
        var candidates = review.Rows.Where(row => row.CanPrepare && row.Local == SavedListLocal.None &&
            row.Change == SavedListChange.Added).Take(options.AutoLimit).ToArray();
        if (candidates.Length == 0) return;
        var preset = await ResolveAsync(options, token).ConfigureAwait(false);
        var approval = Describe(source, options, preset);
        if (approval.Digest != source.ApprovalDigest || approval != review.Approval)
            throw new InvalidDataException("Preset.Changed");
        var chosen = new List<SavedListRow>();
        foreach (var row in candidates)
        {
            if (!Authorized()) return;
            if (source.Current![row.Position - 1].PublicVod ||
                verifyVod is not null && await verifyVod(row.MediaId, token).ConfigureAwait(false))
                chosen.Add(row);
        }
        if (chosen.Count == 0) return;
        var current = await LocalAsync(options.Archive, chosen.Select(row => row.MediaId).ToHashSet(), token).ConfigureAwait(false);
        var jobs = chosen.Where(row => !current.ContainsKey(row.MediaId)).Select(row =>
        {
            var job = new Models.DownloadQueueItem
            {
                SourceUrl = LocalVodSearch.YoutubeUrl(row.MediaId), VideoId = row.MediaId, ExpectedYoutubeMediaId = row.MediaId,
                Title = row.Title, QualityPresetId = preset.Quality.Id, PreferredVideoContainer = preset.Container,
                SubtitleOptions = preset.Subtitles.Copy(), SponsorBlockOptions = preset.SponsorBlock.Copy()
            };
            preset.ApplyOutput(job);
            return job;
        }).ToArray();
        if (jobs.Length == 0 || !Authorized()) return;
        var result = await queue.AdmitAsync(new(Guid.CreateVersion7(), approval.Digest), jobs, false, Authorized, token)
            .ConfigureAwait(false);
        if (result.State != QueueAdmissionState.Accepted) throw new InvalidDataException(Invalid);
    }

    internal void Start()
    {
        lock (sync) worker ??= Task.Run(WatchAsync);
    }

    internal Task<SavedListReview?> CheckDueAsync(Guid id, CancellationToken token = default) =>
        ScanAsync(id, true, token);

    private void Wake()
    {
        lock (sync) if (wake.CurrentCount == 0) wake.Release();
    }

    private async Task WatchAsync()
    {
        var token = stop.Token;
        var deferred = new Dictionary<Guid, DateTimeOffset>();
        DateTimeOffset Eligible(SavedListSource source) =>
            deferred.TryGetValue(source.Revision, out var retry) && retry > source.NextAttempt
                ? retry : source.NextAttempt!.Value;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var delay = Timeout.InfiniteTimeSpan;
                try
                {
                    var watches = await ReadAsync(token).ConfigureAwait(false);
                    foreach (var key in deferred.Keys.ToArray())
                        if (!watches.Any(w => w.Revision == key)) deferred.Remove(key);
                    var next = watches.Where(w => w.IsWatching).MinBy(Eligible);
                    if (next is not null)
                    {
                        delay = Eligible(next) - clock.GetUtcNow();
                        if (delay <= TimeSpan.Zero)
                        {
                            try
                            {
                                if (await CheckDueAsync(next.Id, token).ConfigureAwait(false) is not null) continue;
                            }
                            catch (Exception error) when (error is not OperationCanceledException)
                            {
                                // This source may exceed the document budget or encounter a failed
                                // replace. No durable next-attempt timestamp is available in that case.
                                logger.Warning("Saved list checkpoint failed. Deferring this source.");
                                deferred[next.Revision] = clock.GetUtcNow().AddMinutes(15);
                                continue;
                            }
                            delay = TimeSpan.FromMinutes(1);
                        }
                        if (delay > TimeSpan.FromDays(7)) delay = TimeSpan.FromDays(7);
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { continue; }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.Warning("Saved lists could not be checked. Preserving the previous checkpoint.");
                    delay = TimeSpan.FromMinutes(15);
                }
                await wake.WaitAsync(delay, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    internal async Task StopAsync()
    {
        stop.Cancel();
        if (worker is { } running) await running.ConfigureAwait(false);
        await gate.WaitAsync().ConfigureAwait(false);
        gate.Release();
    }

    public void Dispose() => stop.Cancel();
}
