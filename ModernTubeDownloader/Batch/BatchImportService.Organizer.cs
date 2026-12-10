using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Batch;

public sealed partial class BatchImportService
{
    internal async Task<IReadOnlyList<BatchImportSession>> PrepareOrganizerMissingAsync(ApprovedMissingMedia approval, CancellationToken token)
    {
        var review = approval.Evidence;
        if (!review.CanPrepare || approval.Count == 0 || !approval.AcceptedUncertainty &&
            approval.Lists.Any(list => list.Entries.Any(entry => entry.Potential)))
            throw new InvalidDataException("Organizer.MissingChanged");
        var operation = Guid.NewGuid();
        await importGate.WaitAsync(token).ConfigureAwait(false);
        var outcome = DiagnosticOutcome.Failed;
        var prepared = new List<BatchImportSession>();
        logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Import, DiagnosticOutcome.Started,
            OperationId: operation, ParentOperationId: review.Id, Counts: new(Items: approval.Count, Total: approval.Lists.Count,
                AcknowledgedUncertainty: approval.AcceptedUncertainty)));
        try
        {
            foreach (var list in approval.Lists)
            {
                token.ThrowIfCancellationRequested();
                if (queue.IsReadOnly || queue.Storage.State.IsBlocked) throw new IOException("Organizer.Error.Journal");
                var directory = OrganizerPathSafety.DirectoryPath(list.Destination);
                var serialized = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Source = "Organizer", list.Name, list.ListIndex, Directory = directory, list.Preset,
                    Entries = list.Entries.Select(row => new { row.Source.Url, row.Source.Range, row.Quality, row.Container })
                }, JsonDefaults.Options);
                var fingerprint = Convert.ToHexString(SHA256.HashData(serialized));
                var existing = await store.FindImportsAsync(fingerprint, directory, token).ConfigureAwait(false);
                if (existing.FirstOrDefault(value => value.SourceFingerprint == fingerprint) is { } known)
                {
                    prepared.Add(await OpenAsync(known.Id, token).ConfigureAwait(false));
                    continue;
                }
                var session = new BatchImportSession
                {
                    FileName = list.Name, ListName = Path.GetFileNameWithoutExtension(list.Name),
                    SourceFingerprint = fingerprint, DefaultQuality = list.DefaultQuality, DefaultContainer = list.DefaultContainer,
                    PreparedPreset = list.Preset with { Directory = directory }, OutputRoot = directory, OutputDirectory = directory,
                    DestinationExplicitlySelected = true, DestinationConfirmed = !existing.Any(value =>
                        OrganizerPathSafety.Comparer.Equals(value.OutputDirectory, directory))
                };
                var rows = list.Entries.Select((item, index) => PrepareRow(item, fingerprint, index + 1));
                await PublishImportedSessionAsync(session, rows.ToAsyncEnumerable(), token).ConfigureAwait(false);
                prepared.Add(session);
            }
            outcome = DiagnosticOutcome.Completed;
            return prepared;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        { outcome = DiagnosticOutcome.Cancelled; throw; }
        finally
        {
            logger.Event(new(DiagnosticModule.Batch, DiagnosticStage.Import, outcome,
                outcome == DiagnosticOutcome.Failed ? DiagnosticLevel.Warn : DiagnosticLevel.Info, operation, review.Id,
                Counts: new(Items: prepared.Sum(session => session.ImportedCount), Total: prepared.Count)));
            importGate.Release();
        }
    }

    private static BatchImportEntry PrepareRow(MissingMediaEntry item, string fingerprint, int ordinal)
    {
        var row = item.Source.Copy();
        row.OrganizerSourceEntryId = item.Source.Id;
        row.Identity = item.Identity;
        row.Id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{fingerprint}:{ordinal}"))).AsSpan(0, 16));
        row.Ordinal = ordinal;
        row.Status = BatchEntryStatus.Pending;
        row.ErrorKey = null;
        row.FailureEvidence = null;
        row.QueueItemId = null;
        row.AdmissionPending = false;
        row.HasMetadata = false;
        row.EstimatedSizeBytes = null;
        row.DurationSeconds = null;
        row.Removed = false;
        row.Revision = 0;
        return row;
    }
}
