using ModernTubeDownloader.Infrastructure;

namespace ModernTubeDownloader.Organizer;

public sealed partial class DownloadOrganizerService
{
    internal Task<OrganizerPlan> RevalidateDestinationsAsync(OrganizerPlan source, IReadOnlyList<OrganizerSourceList> lists,
        Guid operation, CancellationToken token)
    {
        source.RevokeDestinations();
        return RunOwnedAsync(ct =>
        {
            if (lists.Count != source.ResolvedDestinations.Count) throw new IOException("Organizer.Error.Selection");
            DirectoryFor(source.ScanRoot, "Organizer.Source", mustExist: true, allowRoot: true);
            var destinations = new string[lists.Count];
            for (var index = 0; index < lists.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                var list = lists[index];
                var folder = DirectoryFor(list.DestinationDirectory, "Organizer.Destination", list.Name,
                    volumeChecked: (type, result) => LogVolume(logger, operation, type, result));
                if (IsProtected(folder)) throw new OrganizerPathException("Organizer.Destination", list.Name,
                    new IOException("Organizer.Error.ProtectedFolder"));
                destinations[index] = folder;
            }
            var plan = source.Retarget(operation, destinations);
            foreach (var original in source.Matches)
            {
                ct.ThrowIfCancellationRequested();
                var target = original.Retarget(destinations[original.ListIndex]);
                plan.Matches.Add(target);
                if (target.Status == OrganizerMatchStatus.Found)
                    ApplyTargetOutcome(target);
            }
            DetectTargetConflicts(plan.Matches);
            VerifyDestinationSpace(plan.Matches.Where(match => match.Status == OrganizerMatchStatus.Found));
            logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Validate, DiagnosticOutcome.Progress,
                OperationId: operation, ParentOperationId: source.Id,
                Counts: new(Items: plan.Matches.Count, Matches: plan.Matches.Count(match => match.Status == OrganizerMatchStatus.Found),
                    Conflicts: plan.Matches.Count(match => match.Status == OrganizerMatchStatus.Conflict))));
            return Task.FromResult(plan);
        }, token, operation);
    }

    private static void ApplyTargetOutcome(OrganizerMatch match)
    {
        if (match.SourceOutcome is { } source) (match.Status, match.ReasonKey) = source;
        try
        {
            foreach (var file in match.Files) OrganizerPathSafety.CheckFile(file.Destination, match.DestinationDirectory);
            if (match.Files.All(file => OrganizerPathSafety.Comparer.Equals(file.Source, file.Destination)))
                (match.Status, match.ReasonKey) = (OrganizerMatchStatus.AlreadyOrganized, "Organizer.Reason.Already");
            else if (match.Files.Any(file => OrganizerPathSafety.CheckAncestors(file.Destination) is not null))
                (match.Status, match.ReasonKey) = (OrganizerMatchStatus.Conflict, "Organizer.Reason.Collision");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            var reason = SafeError(error);
            match.Status = reason == "Organizer.Reason.Collision" ? OrganizerMatchStatus.Conflict : OrganizerMatchStatus.Attention;
            match.ReasonKey = reason;
        }
    }

    private static void DetectSourceConflicts(IEnumerable<OrganizerMatch> matches)
    {
        foreach (var group in matches.Where(match => match.MediaPath is not null)
            .GroupBy(match => match.MediaPath!, OrganizerPathSafety.Comparer).Where(group => group.Count() > 1))
            foreach (var match in group)
            {
                match.Status = OrganizerMatchStatus.Conflict;
                match.ReasonKey = "Organizer.Reason.MultipleLists";
                match.SourceOutcome = (match.Status, match.ReasonKey);
            }
    }

    private static void DetectTargetConflicts(IEnumerable<OrganizerMatch> matches)
    {
        var collisions = matches.Where(match => match.Status == OrganizerMatchStatus.Found)
            .SelectMany(match => match.Files.Select(file => (Match: match, file.Destination)))
            .GroupBy(pair => pair.Destination, OrganizerPathSafety.Comparer).Where(group => group.Count() > 1);
        foreach (var group in collisions)
            foreach (var (match, _) in group)
                (match.Status, match.ReasonKey) = (OrganizerMatchStatus.Conflict, "Organizer.Reason.Collision");
    }

    private static void VerifyDestinationSpace(IEnumerable<OrganizerMatch> matches)
    {
        var copies = matches.SelectMany(match => match.Files).Where(file => file.CopyOnly ||
            !OrganizerPathSafety.Comparer.Equals(Path.GetPathRoot(file.Source), Path.GetPathRoot(file.Destination)));
        foreach (var volume in copies.GroupBy(file => Path.GetPathRoot(file.Destination)!, OrganizerPathSafety.Comparer))
            if (new DriveInfo(volume.Key).AvailableFreeSpace < volume.Sum(file => file.Length))
                throw new IOException("Organizer.Error.DestinationSpace");
    }
}
