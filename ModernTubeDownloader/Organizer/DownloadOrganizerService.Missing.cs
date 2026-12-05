using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Organizer;

internal sealed record MissingMediaEntry(BatchImportEntry Source, string Identity, string Quality, PreferredVideoContainer Container);
internal sealed record MissingMediaList(int ListIndex, string Name, string Destination, string DefaultQuality,
    PreferredVideoContainer DefaultContainer, EffectiveDownloadPreset Preset, IReadOnlyList<MissingMediaEntry> Entries);
internal sealed record MissingMediaReview(Guid Id, Guid PlanId, string Root, bool Recursive, bool Complete,
    IReadOnlyList<MissingMediaList> Lists, int AlreadyPresent, int Uncertain)
{
    internal int Count => Lists.Sum(list => list.Entries.Count);
}

public sealed partial class DownloadOrganizerService
{
    private sealed record KnownVariant(string? Path, string? Quality, PreferredVideoContainer Container,
        MediaTimeRange? Range, bool Queued, bool Partial);

    internal Task<MissingMediaReview> ReviewMissingAsync(OrganizerPlan plan, Guid operation, CancellationToken token)
        => RunOwnedAsync(ct => Task.FromResult(CreateMissingReview(plan, operation, ct)), token, operation);

    internal Task<MissingMediaReview> RecheckMissingAsync(OrganizerPlan plan, MissingMediaReview reviewed, CancellationToken token)
        => RunOwnedAsync(async ct =>
        {
            if (!plan.DestinationsCurrent || reviewed.PlanId != plan.Id || reviewed.Count == 0)
                throw new IOException("Organizer.Error.Selection");
            var currentPlan = await BuildPlanCoreAsync(plan.SourceLists, plan.ScanRoot, plan.Recursive, plan.RequireJson,
                Guid.NewGuid(), ct).ConfigureAwait(false);
            var current = CreateMissingReview(currentPlan, reviewed.Id, ct);
            if (!plan.DestinationsCurrent || !current.Complete || !ReviewKeys(current).SequenceEqual(ReviewKeys(reviewed)))
                throw new IOException("Organizer.MissingChanged");
            return reviewed;
        }, token, reviewed.Id);

    private static IEnumerable<string> ReviewKeys(MissingMediaReview review)
        => review.Lists.SelectMany(list => list.Entries.Select(entry => System.Text.Json.JsonSerializer.Serialize(new
        {
            list.ListIndex, list.Destination, list.Preset, entry.Source.Id, entry.Source.Url, entry.Source.Range, entry.Quality, entry.Container
        }, JsonDefaults.Options)));

    private MissingMediaReview CreateMissingReview(OrganizerPlan plan, Guid operation, CancellationToken token)
    {
        if (!plan.DestinationsCurrent || plan.SourceLists.Count == 0) throw new IOException("Organizer.Error.Selection");
        var complete = !plan.IncompleteSourceCoverage && plan.UnidentifiedMediaFiles == 0 && !history.LoadFailed && !queue.IsReadOnly;
        var candidateCount = plan.Matches.Count(match => match.Status == OrganizerMatchStatus.Missing);
        if (!complete) return new(operation, plan.Id, plan.ScanRoot, plan.Recursive, false, [], 0, candidateCount);
        DirectoryFor(plan.ScanRoot, "Organizer.Source", mustExist: true, allowRoot: true);

        var known = new Dictionary<string, List<KnownVariant>>(StringComparer.Ordinal);
        void Record(string url, KnownVariant variant)
        {
            if (!TryIdentity(url, out var identity)) return;
            if (!known.TryGetValue(identity, out var collection)) known[identity] = collection = [];
            collection.Add(variant);
        }
        foreach (var row in history.Snapshot())
        {
            token.ThrowIfCancellationRequested();
            Record(row.SourceUrl, new(row.FinalPath, row.QualityPresetId ?? row.Quality,
                ContainerFor(row.FinalPath), row.RequestedRange, false, row.WasLiveRecording || row.WasPartial));
        }
        foreach (var row in queue.Snapshot())
        {
            token.ThrowIfCancellationRequested();
            if (row.Status is DownloadStatus.Failed or DownloadStatus.Cancelled) continue;
            Record(row.SourceUrl, new(row.FinalFile, row.QualityPresetId,
                row.PreferredVideoContainer != PreferredVideoContainer.Auto ? row.PreferredVideoContainer : ContainerFor(row.FinalFile),
                row.RequestedRange, row.Status != DownloadStatus.Completed, row.LiveSession is not null));
        }

        var available = 0;
        var uncertain = 0;
        var result = new List<MissingMediaList>();
        var locations = new Dictionary<string, HistoryLocationStatus>(OrganizerPathSafety.Comparer);
        foreach (var group in plan.Matches.GroupBy(match => match.ListIndex))
        {
            var source = plan.SourceLists[group.Key];
            var defaults = source.PreparedPreset is { } existing ? existing with
                { Directory = source.DestinationDirectory, Subtitles = existing.Subtitles.Copy(), SponsorBlock = existing.SponsorBlock.Copy() } :
                DownloadPresetLibrary.Resolve(settings.Current, new(Guid.Empty, "", 1, new()), MediaTimeRange.Full,
                    explicitQuality: source.DefaultQuality, explicitContainer: source.DefaultContainer, explicitDirectory: source.DestinationDirectory);
            var entries = new List<MissingMediaEntry>();
            foreach (var match in group)
            {
                token.ThrowIfCancellationRequested();
                if (match.InputEntry is not { } entry || match.Status is OrganizerMatchStatus.Invalid or OrganizerMatchStatus.Duplicate)
                    continue;
                if ((match.Status is OrganizerMatchStatus.Ambiguous or OrganizerMatchStatus.Conflict) ||
                    match.Status == OrganizerMatchStatus.Attention && match.ReasonKey != "Organizer.Reason.Variant")
                { uncertain++; continue; }
                var (quality, container) = BatchImportService.ResolveEntryOptions(entry, source.DefaultQuality, source.DefaultContainer, defaults);
                if (DownloadOptionCompatibilityValidator.Check(entry.Range, defaults.Subtitles, defaults.SponsorBlock, container) != DownloadOptionIssue.None)
                { uncertain++; continue; }
                var variants = known.GetValueOrDefault(match.Identity) ?? [];
                var comparable = variants.Where(variant => !DifferentVariant(variant, quality, container, entry.Range)).ToArray();
                if (comparable.Any(variant => variant.Queued))
                { available++; continue; }
                // A sidecar establishes source identity. Without a canonical
                // variant record for its actual path, it does not prove a
                // different quality, container or time range.
                var canonicalPaths = variants.Select(variant => variant.Path).OfType<string>().ToHashSet(OrganizerPathSafety.Comparer);
                var comparablePaths = comparable.Select(variant => variant.Path).OfType<string>().ToHashSet(OrganizerPathSafety.Comparer);
                if (match.IdentityCandidates.Any(path => !canonicalPaths.Contains(path) || comparablePaths.Contains(path)))
                { available++; continue; }
                var hasUncertainty = false;
                var isAvailable = false;
                foreach (var variant in comparable)
                {
                    if (variant.Partial || variant.Path is not { } path)
                    { hasUncertainty = true; continue; }
                    if (!locations.TryGetValue(path, out var location)) locations[path] = location = HistoryLocationAudit.Check(path);
                    if (location == HistoryLocationStatus.Present) { isAvailable = true; break; }
                    if (location != HistoryLocationStatus.Missing) hasUncertainty = true;
                }
                if (isAvailable) { available++; continue; }
                if (hasUncertainty) { uncertain++; continue; }
                entries.Add(new(entry, match.Identity, quality, container));
            }
            if (entries.Count > 0) result.Add(new(group.Key, source.Name, source.DestinationDirectory,
                source.DefaultQuality, source.DefaultContainer, defaults, entries));
        }
        var review = new MissingMediaReview(operation, plan.Id, plan.ScanRoot, plan.Recursive, true, result, available, uncertain);
        logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Match, DiagnosticOutcome.Progress,
            OperationId: operation, ParentOperationId: plan.Id, Counts: new(Items: plan.Matches.Count, Missing: review.Count,
                Matches: available, Errors: uncertain, Total: result.Count)));
        return review;
    }

    private static PreferredVideoContainer ContainerFor(string? path)
        => PreferredVideoContainerExtensions.TryParseProtocol(Path.GetExtension(path)?.TrimStart('.'), out var format)
            ? format : PreferredVideoContainer.Auto;

    private static bool DifferentVariant(KnownVariant variant, string quality, PreferredVideoContainer container, MediaTimeRange range)
    {
        var knownQuality = variant.Quality?.TrimEnd('p', 'P');
        return quality != "best" && knownQuality is not null && knownQuality != "best" &&
            QualityPreset.All.Any(item => item.Id == knownQuality) && !string.Equals(quality, knownQuality, StringComparison.OrdinalIgnoreCase) ||
            container != PreferredVideoContainer.Auto && variant.Container != PreferredVideoContainer.Auto && variant.Container != container ||
            variant.Range is { } knownRange && knownRange != range;
    }
}
