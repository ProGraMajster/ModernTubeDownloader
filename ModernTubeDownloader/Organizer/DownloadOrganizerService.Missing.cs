using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Organizer;

[Flags]
internal enum MissingMediaCoverage { Complete = 0, Unidentified = 1, ScanIncomplete = 2, HistoryUnavailable = 4, QueueUnavailable = 8 }
internal readonly record struct MissingMediaChoice(int List, Guid Row);
internal sealed record MissingMediaEntry(BatchImportEntry Source, string Identity, string Quality, PreferredVideoContainer Container, bool Potential);
internal sealed record MissingMediaProblem(string Url, string ReasonKey);
internal sealed record MissingMediaList(int ListIndex, string Name, string Destination, string DefaultQuality,
    PreferredVideoContainer DefaultContainer, EffectiveDownloadPreset Preset, IReadOnlyList<MissingMediaEntry> Entries);
internal sealed record MissingMediaReview(Guid Id, Guid PlanId, string Root, bool Recursive, MissingMediaCoverage Coverage,
    IReadOnlyList<MissingMediaList> Lists, int AlreadyPresent, int Uncertain, int Duplicates,
    IReadOnlyList<UnidentifiedRecording> Unidentified, IReadOnlyList<MissingMediaProblem> Problems)
{
    internal bool Complete => Coverage == MissingMediaCoverage.Complete;
    internal bool CanPrepare => (Coverage & ~MissingMediaCoverage.Unidentified) == 0;
    internal int Count => Lists.Sum(list => list.Entries.Count);
    internal int Potential => Lists.Sum(list => list.Entries.Count(entry => entry.Potential));
}
internal sealed record ApprovedMissingMedia(MissingMediaReview Evidence, IReadOnlyList<MissingMediaList> Lists, bool AcceptedUncertainty)
{
    internal int Count => Lists.Sum(list => list.Entries.Count);
}

public sealed partial class DownloadOrganizerService
{
    private sealed record KnownVariant(string? Path, string? Quality, PreferredVideoContainer Container,
        MediaTimeRange? Range, bool Queued, bool Partial);

    internal Task<MissingMediaReview> ReviewMissingAsync(OrganizerPlan plan, Guid operation, CancellationToken token)
        => RunOwnedAsync(ct => Task.FromResult(CreateMissingReview(plan, operation, ct)), token, operation);

    internal Task<ApprovedMissingMedia> RecheckMissingAsync(OrganizerPlan plan, MissingMediaReview reviewed, CancellationToken token)
        => RecheckMissingAsync(plan, reviewed, reviewed.Lists.SelectMany(list => list.Entries.Where(entry => !entry.Potential)
            .Select(entry => new MissingMediaChoice(list.ListIndex, entry.Source.Id))).ToHashSet(), false, token);

    internal Task<ApprovedMissingMedia> RecheckMissingAsync(OrganizerPlan plan, MissingMediaReview reviewed,
        IReadOnlySet<MissingMediaChoice> selected, bool acceptedUncertainty, CancellationToken token)
        => RunOwnedAsync(async ct =>
        {
            var validation = Guid.NewGuid();
            var evidence = reviewed;
            var reason = DiagnosticReason.ORGANIZER_MISSING_REVIEW_CHANGED;
            try
            {
                var lists = reviewed.Lists.Select(list => list with
                {
                    Entries = list.Entries.Where(entry => selected.Contains(new(list.ListIndex, entry.Source.Id))).ToArray()
                }).Where(list => list.Entries.Count > 0).ToArray();
                if (!plan.DestinationsCurrent || reviewed.PlanId != plan.Id) throw new IOException("Organizer.MissingChanged");
                if (!reviewed.CanPrepare || selected.Count == 0 || lists.Sum(list => list.Entries.Count) != selected.Count ||
                    !acceptedUncertainty && lists.Any(list => list.Entries.Any(entry => entry.Potential)))
                {
                    reason = !reviewed.CanPrepare ? DiagnosticReason.ORGANIZER_MISSING_EVIDENCE_UNAVAILABLE :
                        selected.Count == 0 || lists.Sum(list => list.Entries.Count) != selected.Count
                            ? DiagnosticReason.ORGANIZER_MISSING_SELECTION_INVALID : DiagnosticReason.ORGANIZER_MISSING_IDENTITY_UNCERTAIN;
                    throw new IOException("Organizer.Error.Selection");
                }

                var sources = plan.SourceLists.Select(list => list.LoadedFromFile ? list with { Entries = null } : list).ToArray();
                var currentPlan = await BuildPlanCoreAsync(sources, plan.ScanRoot, plan.Recursive, plan.RequireJson,
                    validation, ct).ConfigureAwait(false);
                var current = evidence = CreateMissingReview(currentPlan, reviewed.Id, ct, emit: false);
                if (!plan.DestinationsCurrent || !current.CanPrepare || current.Coverage != reviewed.Coverage ||
                    current.AlreadyPresent != reviewed.AlreadyPresent || current.Uncertain != reviewed.Uncertain ||
                    current.Duplicates != reviewed.Duplicates || !current.Unidentified.SequenceEqual(reviewed.Unidentified) ||
                    !ReviewKeys(current).SequenceEqual(ReviewKeys(reviewed)))
                    throw new IOException("Organizer.MissingChanged");
                LogMissing(current with { PlanId = plan.Id }, validation, reviewed.Id, DiagnosticStage.Validate, DiagnosticOutcome.Completed, acceptedUncertainty);
                return new ApprovedMissingMedia(reviewed, lists, acceptedUncertainty);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                LogMissing(evidence with { PlanId = plan.Id }, validation, reviewed.Id, DiagnosticStage.Validate, DiagnosticOutcome.Denied,
                    acceptedUncertainty, !evidence.CanPrepare ? DiagnosticReason.ORGANIZER_MISSING_EVIDENCE_UNAVAILABLE : reason);
                throw;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                LogMissing(evidence with { PlanId = plan.Id }, validation, reviewed.Id, DiagnosticStage.Validate,
                    DiagnosticOutcome.Cancelled, acceptedUncertainty);
                throw;
            }
        }, token, reviewed.Id);

    private static IEnumerable<string> ReviewKeys(MissingMediaReview review)
        => review.Lists.SelectMany(list => list.Entries.Select(entry => System.Text.Json.JsonSerializer.Serialize(new
        {
            list.ListIndex, list.Destination, list.Preset, entry.Source.Ordinal, entry.Source.Url, entry.Source.Range, entry.Quality, entry.Container, entry.Potential
        }, JsonDefaults.Options)));

    private MissingMediaReview CreateMissingReview(OrganizerPlan plan, Guid operation, CancellationToken token, bool emit = true)
    {
        if (!plan.DestinationsCurrent || plan.SourceLists.Count == 0) throw new IOException("Organizer.Error.Selection");
        var coverage = MissingMediaCoverage.Complete;
        if (plan.IncompleteSourceCoverage) coverage |= MissingMediaCoverage.ScanIncomplete;
        if (plan.UnidentifiedMediaFiles > 0) coverage |= MissingMediaCoverage.Unidentified;
        if (history.LoadFailed) coverage |= MissingMediaCoverage.HistoryUnavailable;
        if (queue.IsReadOnly || queue.Storage.State.IsBlocked) coverage |= MissingMediaCoverage.QueueUnavailable;
        var duplicates = plan.Matches.Count(match => match.Status == OrganizerMatchStatus.Duplicate);
        if ((coverage & ~MissingMediaCoverage.Unidentified) != 0)
        {
            var unconfirmed = plan.Matches.Where(match => match.Status == OrganizerMatchStatus.Missing)
                .Select(match => new MissingMediaProblem(match.Url, "Organizer.MissingIncomplete")).ToArray();
            return Finish([], 0, unconfirmed);
        }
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
        var problems = new List<MissingMediaProblem>();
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
                if (match.InputEntry is not { } entry || match.Status == OrganizerMatchStatus.Duplicate)
                    continue;
                if ((match.Status is OrganizerMatchStatus.Invalid or OrganizerMatchStatus.Ambiguous or OrganizerMatchStatus.Conflict) ||
                    match.Status == OrganizerMatchStatus.Attention && match.ReasonKey != "Organizer.Reason.Variant")
                { problems.Add(new(match.Url, match.ReasonKey)); continue; }
                var (quality, container) = BatchImportService.ResolveEntryOptions(entry, source.DefaultQuality, source.DefaultContainer, defaults);
                if (DownloadOptionCompatibilityValidator.Check(entry.Range, defaults.Subtitles, defaults.SponsorBlock, container) is
                    var issue && issue != DownloadOptionIssue.None)
                { problems.Add(new(match.Url, DownloadOptionCompatibilityValidator.MessageKey(issue))); continue; }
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
                if (hasUncertainty) { problems.Add(new(match.Url, "Organizer.MissingRecordUnavailable")); continue; }
                entries.Add(new(entry, match.Identity, quality, container, coverage != MissingMediaCoverage.Complete));
            }
            if (entries.Count > 0) result.Add(new(group.Key, source.Name, source.DestinationDirectory,
                source.DefaultQuality, source.DefaultContainer, defaults, entries));
        }
        return Finish(result, available, problems);

        MissingMediaReview Finish(IReadOnlyList<MissingMediaList> lists, int present, IReadOnlyList<MissingMediaProblem> rejected)
        {
            var review = new MissingMediaReview(operation, plan.Id, plan.ScanRoot, plan.Recursive, coverage, lists, present,
                rejected.Count, duplicates, plan.UnidentifiedRecordings, rejected);
            if (emit)
                LogMissing(review, operation, plan.Id, DiagnosticStage.Match,
                    review.CanPrepare ? DiagnosticOutcome.Completed : DiagnosticOutcome.Denied, false,
                    !review.CanPrepare ? DiagnosticReason.ORGANIZER_MISSING_EVIDENCE_UNAVAILABLE :
                    !review.Complete ? DiagnosticReason.ORGANIZER_MISSING_IDENTITY_UNCERTAIN : null);
            return review;
        }
    }

    private void LogMissing(MissingMediaReview review, Guid operation, Guid parent, DiagnosticStage stage,
        DiagnosticOutcome outcome, bool accepted, DiagnosticReason? reason = null)
    {
        var potential = review.Potential;
        logger.Event(new(DiagnosticModule.Organizer, stage, outcome,
            outcome == DiagnosticOutcome.Denied ? DiagnosticLevel.Warn : DiagnosticLevel.Info, operation, parent,
            Counts: new(Missing: review.Count - potential, Potential: potential, Matches: review.AlreadyPresent,
                Errors: review.Uncertain, Duplicates: review.Duplicates, Unidentified: review.Unidentified.Count,
                Code: (int)review.Coverage, AcknowledgedUncertainty: accepted,
                ScanComplete: !review.Coverage.HasFlag(MissingMediaCoverage.ScanIncomplete),
                HistoryAvailable: !review.Coverage.HasFlag(MissingMediaCoverage.HistoryUnavailable),
                QueueAvailable: !review.Coverage.HasFlag(MissingMediaCoverage.QueueUnavailable)))
        { Reason = reason, RelatedOperations = [review.PlanId] });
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
