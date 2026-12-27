using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

internal sealed class PlaylistJoinException(string key, int? position = null, string? facts = null) : InvalidOperationException(key)
{
    internal string? Details => position is { } number
        ? "#" + number.ToString(CultureInfo.InvariantCulture) + (facts is null ? "" : " · " + facts)
        : facts;
}

internal sealed record PlaylistJoinInput(PlaylistJoinPart Part, string Path, PlaylistJoinReceipt Receipt);
internal sealed record PlaylistJoinMedia(double Seconds, IReadOnlyDictionary<string, string> Fields)
{
    internal string[] Differences(PlaylistJoinMedia other) => Fields.Keys.Where(key => Fields[key] != other.Fields.GetValueOrDefault(key)).ToArray();
    internal double TimeBase(int stream)
    {
        var terms = Fields[stream == 0 ? "video.time_base" : "audio.time_base"].Split('/');
        if (terms is not [var numerator, var denominator] || !int.TryParse(numerator, out var a) || !int.TryParse(denominator, out var b) ||
            a <= 0 || b <= 0) throw new PlaylistJoinException("Join.Verification", facts: "time_base");
        return (double)a / b;
    }
}

internal sealed class PlaylistJoinService(AppPaths paths, SettingsService settings, DownloadQueueService queue,
    HistoryService history, ToolManager tools, IAppLogger logger)
{
    private readonly AsyncProcessRunner processes = new(logger);

    internal static void Validate(PlaylistJoinPlan plan)
    {
        if (plan.Version != 1 || plan.ImportId == Guid.Empty || string.IsNullOrWhiteSpace(plan.PlaylistId) || plan.PlaylistId.Length > 1024 ||
            plan.Parts.IsDefault || plan.Parts.Length is < 2 or > PlaylistJoinPlan.MaximumParts)
            throw new PlaylistJoinException("Join.Count");
        if (!plan.FileName.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || plan.FileName.Length > 164)
            throw new PlaylistJoinException("Join.Name");
        OrganizerPathSafety.ValidateName(plan.FileName);
        if (!Path.IsPathFullyQualified(plan.Directory) || OrganizerPathSafety.LocalPath(Path.Combine(plan.Directory, plan.FileName)).Length > 240)
            throw new PlaylistJoinException("Join.Name");
        if (plan.Parts.Select(part => part.Position).Distinct().Count() != plan.Parts.Length ||
            plan.Parts.Select(part => part.JobId).Distinct().Count() != plan.Parts.Length ||
            plan.Parts.Select(part => part.SourceUrl).Distinct(StringComparer.Ordinal).Count() != plan.Parts.Length ||
            plan.Parts.Any(part => part.Position < 1 || part.JobId == Guid.Empty || part.Title.Length > 1024 ||
                string.IsNullOrWhiteSpace(part.VideoId) || part.VideoId.Length > 256 || part.SourceUrl.Length > 4096 ||
                !YtDlpMetadataService.TryValidateSourceUrl(part.SourceUrl, out _, out _) ||
                part.Receipt is { } receipt && !ValidReceipt(receipt)))
            throw new PlaylistJoinException("Join.Invalid");
    }

    private static bool ValidReceipt(PlaylistJoinReceipt receipt) => receipt.Bytes > 0 &&
        receipt.Sha256 is { Length: 64 } && receipt.Sha256.All(char.IsAsciiHexDigit);

    internal static string Variant(DownloadQueueItem item) => Convert.ToHexStringLower(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            item.QualityPresetId, item.PreferredVideoContainer, item.RequestedRange, item.SubtitleOptions, item.SponsorBlockOptions,
            Media = YtDlpJobOptions.MediaForEditing(item)
        }, JsonDefaults.Options)));

    internal static bool MatchesJob(PlaylistJoinPlan plan, PlaylistJoinPart part, DownloadQueueItem job) =>
        job.PlaylistJoin is null && job.LiveSession is null && job.Id == part.JobId &&
        (part.JobSessionId is null || job.JobSessionId == part.JobSessionId) &&
        job.PlaylistId == plan.PlaylistId && job.PlaylistIndex == part.Position &&
        job.VideoId == part.VideoId && job.SourceUrl == part.SourceUrl &&
        (part.Variant is null || Variant(job) == part.Variant);

    internal static PlaylistJoinReceipt? PrimaryReceipt(DownloadHistoryEntry row)
    {
        var matches = row.Artifacts?.Where(artifact => artifact is
            { Kind: DownloadArtifactKind.PrimaryMedia, Required: true, State: DownloadArtifactState.Published, Format: "mp4" } &&
            artifact.JobId == row.QueueItemId && OrganizerPathSafety.Comparer.Equals(artifact.Path, row.FinalPath)).ToArray();
        if (matches is [{ Id: var id, Bytes: { } length, Sha256: { } hash }])
        {
            var receipt = new PlaylistJoinReceipt(id, length, hash);
            return ValidReceipt(receipt) ? receipt : null;
        }
        // Organizer/History can already carry a separately verified digest for a legacy primary.
        if (row.Artifacts is null && row is { FileSha256: { } legacyHash, FileSizeBytes: { } legacySize } &&
            Path.GetExtension(row.FinalPath).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            var receipt = new PlaylistJoinReceipt(Guid.Empty, legacySize, legacyHash);
            if (ValidReceipt(receipt)) return receipt;
        }
        return null;
    }

    internal PlaylistJoinInput Resolve(PlaylistJoinPlan plan, PlaylistJoinPart part)
    {
        if (queue.Find(part.JobId) is { } job)
        {
            if (!MatchesJob(plan, part, job)) throw new PlaylistJoinException("Join.Changed", part.Position);
            if (job.Status == DownloadStatus.Cancelled)
                throw new PlaylistJoinException(job.StatusMessageKey is "Archive.Existing" or "Selection.GroupArchiveStop"
                    ? "Join.Archived" : job.StatusMessageKey == "Selection.ScopeStopped" ? "Join.Filtered" : "Join.PartCancelled", part.Position);
            if (job.Status is DownloadStatus.Failed or DownloadStatus.Partial)
                throw new PlaylistJoinException(job.FailureMessageKey switch
                {
                    "Analysis.MetadataOnly" => "Join.NoFormats",
                    "Join.Changed" => "Join.Changed",
                    _ => "Join.PartFailed"
                }, part.Position);
            if (job.Status != DownloadStatus.Completed) throw new PlaylistJoinException("Join.Waiting", part.Position);
        }
        if (history.Find(part.JobId) is not { IsPlaylistJoin: false, WasLiveRecording: false, WasPartial: false } row ||
            row.PlaylistId != plan.PlaylistId || row.PlaylistIndex != part.Position || row.VideoId != part.VideoId || row.SourceUrl != part.SourceUrl)
            throw new PlaylistJoinException("Join.Missing", part.Position);
        if (PrimaryReceipt(row) is not { } receipt) throw new PlaylistJoinException("Join.Unverified", part.Position);
        if (part.Receipt is { } expected && !Same(receipt, expected)) throw new PlaylistJoinException("Join.Changed", part.Position);
        return new(part, row.FinalPath, receipt);
    }

    private static bool Same(PlaylistJoinReceipt a, PlaylistJoinReceipt b) =>
        a.ArtifactId == b.ArtifactId && a.Bytes == b.Bytes && string.Equals(a.Sha256, b.Sha256, StringComparison.OrdinalIgnoreCase);

    internal async Task<PlaylistJoinMedia> PreviewInputAsync(PlaylistJoinInput input, CancellationToken token)
    {
        await using var executable = await tools.AcquireAsync(ExternalToolKind.Ffmpeg, token).ConfigureAwait(false);
        return await InspectFileAsync(executable.FfprobePath ?? throw new PlaylistJoinException("Join.Tools"),
            input, null, token).ConfigureAwait(false);
    }

    internal (IReadOnlyList<VolumeSpace> Volumes, decimal MinimumWork) PreviewSpace(
        string destination, long bytes, IReadOnlyList<StorageAllocation> downloads)
    {
        var work = OrganizerPathSafety.DirectoryPath(settings.Current.TemporaryDirectory, allowRoot: true);
        destination = OrganizerPathSafety.DirectoryPath(destination, allowRoot: true);
        var staging = PlaylistJoinSpace.ForJoin(work, destination, bytes, 0, WindowsStorageVolume.CanRename(work, destination));
        var baseWork = (decimal)staging[0].Bytes + QueueStorageSafety.FreeSpaceReserve;
        var retainedOnWork = downloads.Where(download => queue.Storage.SameVolume(work, download.Directory)).Sum(download => (decimal)download.Bytes);
        return (queue.Storage.Space([.. staging, .. downloads]), baseWork + retainedOnWork);
    }

    internal async Task ExecuteAsync(DownloadQueueItem job, Action<Action<DownloadQueueItem>, bool> update, CancellationToken token)
    {
        var plan = job.PlaylistJoin ?? throw new PlaylistJoinException("Join.Invalid");
        Validate(plan);
        var workspace = ReadyWorkspace(job);
        using var space = queue.Storage.OpenReservation();
        var publisher = new DownloadArtifactPublisher(paths, queue.Storage, space);
        if (await publisher.ResumeAsync(job, token).ConfigureAwait(false) is { } recovered)
        {
            await CompleteAsync(job, plan, recovered, update, token, workspace, job.PlaylistJoinPrepared, token)
                .ConfigureAwait(false);
            return;
        }
        if (job.PlaylistJoinPrepared is { } finished)
        {
            await PublishPreparedAsync(job, plan, finished, publisher, space, update, token).ConfigureAwait(false);
            return;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(PlaylistJoinSpace.LocalWorkTimeout);
        var cancellation = limit.Token;
        await CleanScratchAsync(workspace, plan, null, cancellation).ConfigureAwait(false);
        // The conventional name alone is no proof of ownership. A previous
        // incomplete file or an unexpected occupant stays where we found it.
        if (OrganizerPathSafety.CheckAncestors(workspace, directoriesOnly: true) is not null &&
            Directory.EnumerateFileSystemEntries(workspace).Any())
            workspace = Path.Combine(settings.Current.TemporaryDirectory, Guid.NewGuid().ToString("N"),
                "playlist-joins", job.JobSessionId.ToString("N"));
        var inputs = plan.Parts.Select(part => Resolve(plan, part)).ToArray();
        if (inputs.Any(input => input.Part.Receipt is null))
        {
            plan = plan with { Parts = [.. inputs.Select(input => input.Part with { Receipt = input.Receipt })] };
            update(item => item.PlaylistJoin = plan, true);
            await queue.SaveAsync(token).ConfigureAwait(false);
        }
        OrganizerPathSafety.CheckAncestors(workspace, directoriesOnly: true);
        var total = PlaylistJoinSpace.InputBytes(inputs.Select(input => input.Receipt.Bytes));
        OrganizerPathSafety.DirectoryPath(plan.Directory, allowRoot: true);
        var adopt = WindowsStorageVolume.CanRename(workspace, plan.Directory);
        space.Refresh(PlaylistJoinSpace.ForJoin(workspace, plan.Directory, total, 0, adopt));
        using var owned = OrganizerPathSafety.HoldDirectory(workspace, true, "OutputOptions.UnsafePath");
        await using var ffmpeg = await tools.AcquireAsync(ExternalToolKind.Ffmpeg, cancellation).ConfigureAwait(false);
        var ffprobe = ffmpeg.FfprobePath ?? throw new PlaylistJoinException("Join.Tools");
        update(item =>
        {
            item.Status = DownloadStatus.Merging;
            item.StatusMessageKey = "Join.Running";
        }, true);

        var started = System.Diagnostics.Stopwatch.StartNew();
        var files = new List<string>(inputs.Length);
        var timing = new List<(double Duration, PacketRange[] Ranges)>(inputs.Length);
        using var expected = new PacketDigest();
        double duration = 0;
        long copied = 0;
        PlaylistJoinMedia? first = null;
        var manifest = Path.Combine(workspace, "parts.ffconcat");
        try
        {
            for (var index = 0; index < inputs.Length; index++)
            {
                var name = $"part-{index:D3}.mp4";
                files.Add(name);
                var copy = Path.Combine(workspace, name);
                var inspected = await InspectFileAsync(ffprobe, inputs[index], copy, cancellation).ConfigureAwait(false);
                if (first?.Differences(inspected) is { Length: > 0 } differences)
                    throw new PlaylistJoinException("Join.Incompatible", inputs[index].Part.Position, string.Join(", ", differences));
                first ??= inspected;
                duration += inspected.Seconds;
                PlaylistJoinSpace.CheckDuration(duration);
                copied += inputs[index].Receipt.Bytes;
                space.Refresh(PlaylistJoinSpace.ForJoin(workspace, plan.Directory, total, copied, adopt));
                timing.Add((inspected.Seconds, await ScanPacketsAsync(ffprobe, copy, expected, inputs[index].Part.Position, cancellation).ConfigureAwait(false)));
            }
            var script = new List<string> { "ffconcat version 1.0" };
            for (var index = 0; index < files.Count; index++)
            {
                script.Add($"file '{files[index]}'");
                if (index + 1 == files.Count) continue;
                var minimum = Enumerable.Range(0, 2).Max(stream => (timing[index].Ranges[stream].End -
                    timing[index + 1].Ranges[stream].Start) * first!.TimeBase(stream));
                var additional = Math.Max(0, minimum - timing[index].Duration);
                if (additional > 0.075)
                    throw new PlaylistJoinException("Join.Incompatible", inputs[index + 1].Part.Position, "packet timing");
                var offset = Math.Ceiling((timing[index].Duration + additional) * 1_000_000) / 1_000_000;
                script.Add("duration " + offset.ToString("F6", CultureInfo.InvariantCulture));
                duration += offset - timing[index].Duration;
            }

            var commands = Encoding.ASCII.GetBytes(string.Join("\n", script) + "\n");
            var marker = Encoding.ASCII.GetBytes($"# MTD {job.JobSessionId:N} {Convert.ToHexString(SHA256.HashData(commands))}\n");
            await using (var file = new FileStream(manifest, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
            {
                await file.WriteAsync(commands, cancellation).ConfigureAwait(false);
                await file.WriteAsync(marker, cancellation).ConfigureAwait(false);
            }
        }
        catch
        {
            // Do not turn cancellation into an unbounded re-read of all inputs.
            // A retry can still verify any copies that did not fit this budget.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await CleanScratchAsync(workspace, plan, null, cleanup.Token, bestEffort: true).ConfigureAwait(false);
            throw;
        }
        var prepared = Path.Combine(workspace, "joined.mp4");
        adopt = WindowsStorageVolume.CanRename(workspace, plan.Directory);
        space.Refresh(PlaylistJoinSpace.ForJoin(workspace, plan.Directory, total, total, adopt));
        var combined = await processes.RunAsync(new ProcessRunRequest(ffmpeg.ExecutablePath,
            ["-hide_banner", "-v", "error", "-xerror", "-nostdin", "-n", "-protocol_whitelist", "file",
             "-f", "concat", "-safe", "1", "-auto_convert", "0", "-i", manifest,
             "-map", "0:v:0", "-map", "0:a:0", "-map_metadata", "-1", "-map_chapters", "-1",
             "-c", "copy", "-movflags", "+faststart", prepared], workspace)
            {
                CaptureCharactersPerStream = 64 * 1024, StopOnCaptureLimit = true,
                Started = () =>
                {
                    logger.Info($"Playlist join FFmpeg started JobId={job.Id}");
                    DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.PlaylistJoinStarted);
                }
            }, cancellation).ConfigureAwait(false);
        if (!combined.IsSuccess || combined.OutputTruncated) throw new PlaylistJoinException("Join.ToolFailed");
        var actual = await ProbeAsync(ffprobe, prepared, null, cancellation).ConfigureAwait(false);
        if (first!.Differences(actual).Where(field => field != "video.r_frame_rate").ToArray() is { Length: > 0 } outputDifferences)
            throw new PlaylistJoinException("Join.Verification", facts: string.Join(", ", outputDifferences));
        // MP4 duration rounds at each boundary, including the equivalent of one AAC priming interval.
        if (Math.Abs(actual.Seconds - duration) > 0.05 + 0.025 * files.Count)
            throw new PlaylistJoinException("Join.Verification", facts: "duration");
        using var observed = new PacketDigest();
        await ScanPacketsAsync(ffprobe, prepared, observed, null, cancellation).ConfigureAwait(false);
        if (observed.Take() != expected.Take()) throw new PlaylistJoinException("Join.Verification", facts: "packets");
        cancellation.ThrowIfCancellationRequested();
        using (var file = File.OpenHandle(prepared, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            RandomAccess.FlushToDisk(file);
        var stamp = await DownloadArtifactPublisher.InspectAsync(prepared, cancellation).ConfigureAwait(false);
        logger.Info($"Playlist join verified JobId={job.Id} Parts={inputs.Length} WorkBytes={total + stamp.Bytes} ElapsedMs={started.ElapsedMilliseconds}");
        var ready = new PreparedPlaylistJoin(workspace, stamp.Bytes, stamp.Hash, actual.Seconds);
        update(item =>
        {
            item.PlaylistJoinPrepared = ready;
            item.Status = DownloadStatus.Finalizing;
            item.StatusMessageKey = "Queue.Detail.Finalizing";
        }, true);
        await queue.SaveAsync(cancellation).ConfigureAwait(false);
        DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.PlaylistJoinVerified);
        await PublishPreparedAsync(job, plan, ready, publisher, space, update, cancellation).ConfigureAwait(false);
    }

    private string ReadyWorkspace(DownloadQueueItem job)
    {
        var name = job.JobSessionId.ToString("N");
        if (job.PlaylistJoinPrepared is not { } ready)
            return Path.Combine(settings.Current.TemporaryDirectory, "playlist-joins", name);
        var workspace = OrganizerPathSafety.LocalPath(ready.Workspace);
        if (Path.GetFileName(workspace) != name || Path.GetFileName(Path.GetDirectoryName(workspace)) != "playlist-joins" ||
            ready.Bytes <= 0 || ready.Sha256 is not { Length: 64 } || !ready.Sha256.All(char.IsAsciiHexDigit) ||
            !double.IsFinite(ready.Seconds) || ready.Seconds <= 0)
            throw new InvalidDataException("OutputOptions.InvalidJournal");
        return workspace;
    }

    private async Task PublishPreparedAsync(DownloadQueueItem job, PlaylistJoinPlan plan, PreparedPlaylistJoin ready,
        DownloadArtifactPublisher publisher, QueueStorageSafety.Reservation space,
        Action<Action<DownloadQueueItem>, bool> update, CancellationToken token)
    {
        space.Refresh(new StorageAllocation(plan.Directory,
            WindowsStorageVolume.CanRename(ready.Workspace, plan.Directory) ? 0 : ready.Bytes));
        using var folder = OrganizerPathSafety.HoldDirectory(ready.Workspace, false, "OutputOptions.UnsafePath");
        var result = await publisher.PublishAsync(job, ready.Workspace, plan.Directory, plan.FileName,
            [new(DownloadArtifactKind.PrimaryMedia, "mp4", Path.Combine(ready.Workspace, "joined.mp4"), Required: true,
                MediaProbe: new("mp4", "h264", "aac", ready.Seconds))], false, settings.Current.ConflictBehavior, token)
            .ConfigureAwait(false);
        await CompleteAsync(job, plan, result, update, CancellationToken.None, ready.Workspace, ready, token)
            .ConfigureAwait(false);
    }

    private async Task CleanScratchAsync(string workspace, PlaylistJoinPlan plan, PreparedPlaylistJoin? ready,
        CancellationToken token, bool bestEffort = false)
    {
        try
        {
            if (OrganizerPathSafety.CheckAncestors(workspace, directoriesOnly: true) is null) return;
            using var directory = OrganizerPathSafety.HoldDirectory(workspace, false, "OutputOptions.UnsafePath");
            // Explicit retries reset the attempt counter. Require evidence in
            // this directory before acting on even an identically named copy.
            var manifest = await RemoveAsync("parts.ffconcat", null, null).ConfigureAwait(false);
            for (var index = 0; index < plan.Parts.Length; index++)
            {
                if (plan.Parts[index].Receipt is { } part)
                    await RemoveAsync($"part-{index:D3}.mp4", part.Bytes, part.Sha256, part).ConfigureAwait(false);
            }
            if (manifest && ready is not null)
                await RemoveAsync("joined.mp4", ready.Bytes, ready.Sha256).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException ||
            error is OperationCanceledException && bestEffort)
        {
            logger.Warning($"Playlist join scratch cleanup failed ({error.GetType().Name}).");
        }

        async Task<bool> RemoveAsync(string name, long? size, string? digest, PlaylistJoinReceipt? receipt = null)
        {
            token.ThrowIfCancellationRequested();
            var path = Path.Combine(workspace, name);
            using var handle = OrganizerPathSafety.CreateFile(path, 0x80010000, 1, IntPtr.Zero, 3,
                0x00200000, IntPtr.Zero);
            if (handle.IsInvalid || !ToolCleanupFile.HasSingleLink(handle) ||
                (File.GetAttributes(handle) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return false;
            using var file = new FileStream(handle, FileAccess.Read, 81920);
            // Copies can exist before FFmpeg has a manifest. Bind each to the
            // original file object as well as the approved bytes and session.
            if (receipt is not null && OrganizerPathSafety.CheckAncestors(path + ".mtd") is null) return false;
            using var proof = receipt is null ? null : new FileStream(
                ToolCleanupFile.Open(path + ".mtd", directory: false), FileAccess.Read);
            if (proof is not null)
            {
                if (proof.Length != 32 || !ToolCleanupFile.HasSingleLink(proof.SafeFileHandle)) return false;
                var bytes = new byte[32];
                await proof.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
                if (!bytes.AsSpan().SequenceEqual(CopyProof(path, file, receipt!))) return false;
            }
            if (digest is not null)
            {
                if (file.Length != size || !string.Equals(digest,
                    Convert.ToHexString(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)),
                    StringComparison.OrdinalIgnoreCase)) return false;
            }
            else
            {
                if (file.Length is <= 0 or > 8192) return false;
                var data = new byte[file.Length];
                await file.ReadExactlyAsync(data, token).ConfigureAwait(false);
                var marker = Encoding.ASCII.GetBytes($"# MTD {Path.GetFileName(workspace)} ");
                var split = data.Length - marker.Length - 65;
                if (split <= 0 || !data.AsSpan().StartsWith("ffconcat version 1.0\n"u8) ||
                    !data.AsSpan(split).StartsWith(marker) || data[^1] != '\n' ||
                    Encoding.ASCII.GetString(data, split + marker.Length, 64) !=
                        Convert.ToHexString(SHA256.HashData(data.AsSpan(0, split)))) return false;
            }
            ToolCleanupFile.MarkForDeletion(handle);
            if (proof is not null) ToolCleanupFile.MarkForDeletion(proof.SafeFileHandle);
            return true;
        }
    }

    private static byte[] CopyProof(string path, FileStream copy, PlaylistJoinReceipt receipt)
    {
        var id = PublicationFileIdentity.Read(copy.SafeFileHandle) ?? throw new InvalidDataException("Join.Changed");
        return SHA256.HashData(Encoding.ASCII.GetBytes(
            $"MTD1/{Path.GetFileName(Path.GetDirectoryName(path))}/{Path.GetFileName(path)}/{id.VolumeSerial:X}/{id.FileIdLow:X}/{id.FileIdHigh:X}/{receipt.Sha256}"));
    }

    private async Task CompleteAsync(DownloadQueueItem job, PlaylistJoinPlan plan, DownloadArtifact[] artifacts,
        Action<Action<DownloadQueueItem>, bool> update, CancellationToken token,
        string workspace, PreparedPlaylistJoin? ready, CancellationToken cleanupToken)
    {
        var primary = artifacts.Single();
        if (primary is not { Kind: DownloadArtifactKind.PrimaryMedia, State: DownloadArtifactState.Published, Path: { } path,
                Format: "mp4", MediaProbe: { } probe })
            throw new PlaylistJoinException("Join.Verification");
        var existing = history.Find(job.Id);
        var completed = existing?.CompletedAt ?? DateTimeOffset.UtcNow;
        if (existing?.Artifacts?.SequenceEqual(artifacts) != true)
        {
            await history.AddAsync(new(job.Id, job.Title, "", "", "", "", path, completed, "Concatenated",
                PlaylistId: plan.PlaylistId, PlaylistTitle: job.Title, PartsCount: plan.Parts.Length, DurationSeconds: probe.DurationSeconds,
                FileSizeBytes: primary.Bytes)
            { PlaylistImportId = plan.ImportId, IsPlaylistJoin = true, Artifacts = [.. artifacts], FileSha256 = primary.Sha256 }, token)
                .ConfigureAwait(false);
            DownloadRecoveryCheckpoint.Reach(DownloadRecoveryPoint.HistorySaved);
        }
        // A consumer may shut down as soon as it observes Completed. Keep the
        // worker alive through verified cleanup, including on journal recovery.
        await CleanScratchAsync(workspace, plan, ready, cleanupToken, bestEffort: true).ConfigureAwait(false);
        update(item =>
        {
            item.FinalFile = path;
            item.Artifacts = [.. artifacts];
            item.Status = DownloadStatus.Completed;
            item.StatusMessageKey = "Join.Completed";
            item.ProgressPercent = 100;
            item.CompletedAt = completed;
            item.PlaylistJoinPrepared = null;
        }, true);
    }

    private async Task<PlaylistJoinMedia> InspectFileAsync(string ffprobe, PlaylistJoinInput input, string? copy, CancellationToken token)
    {
        var source = OrganizerPathSafety.LocalPath(input.Path);
        try
        {
            using var folder = OrganizerPathSafety.HoldDirectory(Path.GetDirectoryName(source)!, false, "OutputOptions.UnsafePath");
            if (OrganizerPathSafety.CheckAncestors(source) is not { } attributes || (attributes & FileAttributes.Directory) != 0)
                throw new PlaylistJoinException("Join.Missing", input.Part.Position);
            await using var original = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            if (original.Length != input.Receipt.Bytes) throw new PlaylistJoinException("Join.Changed", input.Part.Position);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var staged = copy is null ? null : ToolCleanupFile.CreateExclusive(copy))
            {
                try
                {
                    var buffer = new byte[81920];
                    int length;
                    while ((length = await original.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
                    {
                        digest.AppendData(buffer.AsSpan(0, length));
                        if (staged is not null) await staged.WriteAsync(buffer.AsMemory(0, length), token).ConfigureAwait(false);
                    }
                    if (!string.Equals(Convert.ToHexString(digest.GetHashAndReset()), input.Receipt.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new PlaylistJoinException("Join.Changed", input.Part.Position);
                    if (staged is not null)
                    {
                        await staged.FlushAsync(token).ConfigureAwait(false);
                        var stamp = CopyProof(copy!, staged, input.Receipt);
                        using var proof = ToolCleanupFile.CreateExclusive(copy! + ".mtd");
                        proof.Write(stamp);
                        proof.Flush(true);
                    }
                }
                catch
                {
                    if (staged is not null && ToolCleanupFile.HasSingleLink(staged.SafeFileHandle))
                        PublicationFileIdentity.MarkForDeletion(staged.SafeFileHandle);
                    throw;
                }
            }
            return await ProbeAsync(ffprobe, copy ?? source, input.Part.Position, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is DirectoryNotFoundException or FileNotFoundException)
        { throw new PlaylistJoinException("Join.Missing", input.Part.Position); }
        catch (UnauthorizedAccessException)
        { throw new PlaylistJoinException("Join.Access", input.Part.Position); }
    }

    private static readonly string[] VideoFields = ["codec_name", "codec_tag_string", "profile", "level", "width", "height",
        "pix_fmt", "field_order", "sample_aspect_ratio", "r_frame_rate", "time_base", "color_range", "color_space",
        "color_transfer", "color_primaries", "chroma_location", "extradata_hash"];
    private static readonly string[] AudioFields = ["codec_name", "codec_tag_string", "profile", "sample_fmt", "sample_rate",
        "channels", "channel_layout", "time_base", "extradata_hash"];

    private async Task<PlaylistJoinMedia> ProbeAsync(string tool, string file, int? position, CancellationToken token)
    {
        var result = await processes.RunAsync(new ProcessRunRequest(tool,
            ["-v", "error", "-protocol_whitelist", "file", "-show_format", "-show_streams", "-show_chapters",
             "-show_data_hash", "sha256", "-of", "json", file])
            { CaptureCharactersPerStream = 256 * 1024, StopOnCaptureLimit = true }, token).ConfigureAwait(false);
        if (!result.IsSuccess || result.OutputTruncated) throw new PlaylistJoinException("Join.Unsupported", position);
        using var json = JsonDocument.Parse(result.StandardOutputText, new JsonDocumentOptions { MaxDepth = 32 });
        var root = json.RootElement;
        var streams = root.GetProperty("streams");
        var format = root.GetProperty("format");
        if (streams.GetArrayLength() != 2 || Value(streams[0], "codec_type") != "video" || Value(streams[1], "codec_type") != "audio" ||
            Value(streams[0], "codec_name") != "h264" || Value(streams[1], "codec_name") != "aac" ||
            Value(streams[0], "pix_fmt") != "yuv420p" || Value(streams[0], "color_transfer") is "smpte2084" or "arib-std-b67" ||
            streams.EnumerateArray().Any(s => s.TryGetProperty("side_data_list", out var side) && side.GetArrayLength() != 0 ||
                !Value(s, "extradata_hash").StartsWith("SHA256:", StringComparison.Ordinal) ||
                s.TryGetProperty("disposition", out var flags) && flags.EnumerateObject().Any(flag => flag.Name != "default" && flag.Value.GetInt32() != 0)) ||
            !Value(format, "format_name").Split(',').Contains("mp4", StringComparer.Ordinal) ||
            format.TryGetProperty("tags", out var tags) && Value(tags, "major_brand").StartsWith("qt", StringComparison.OrdinalIgnoreCase) ||
            root.TryGetProperty("chapters", out var chapters) && chapters.GetArrayLength() != 0 ||
            !double.TryParse(Value(format, "duration"), CultureInfo.InvariantCulture, out var seconds) || !double.IsFinite(seconds) || seconds <= 0)
            throw new PlaylistJoinException("Join.Unsupported", position);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in VideoFields) fields["video." + key] = Value(streams[0], key);
        foreach (var key in AudioFields) fields["audio." + key] = Value(streams[1], key);
        return new(seconds, fields);
    }

    private sealed record PacketRange(long Start, long End);

    private async Task<PacketRange[]> ScanPacketsAsync(string probe, string file, PacketDigest digest, int? position, CancellationToken token)
    {
        var states = new long?[] { null, null };
        var counts = new int[2];
        var ranges = new PacketRange?[2];
        var invalid = false;
        var result = await processes.RunAsync(new ProcessRunRequest(probe,
            ["-v", "error", "-protocol_whitelist", "file", "-show_packets", "-show_data_hash", "sha256",
             "-show_entries", "packet=stream_index,pts,dts,duration,data_hash", "-of", "compact=p=1:nk=0", file],
            StandardOutputLine: line =>
            {
                if (invalid || !line.StartsWith("packet|", StringComparison.Ordinal)) return;
                var values = line.Split('|');
                string Field(string name) => values.FirstOrDefault(value => value.StartsWith(name, StringComparison.Ordinal))?[name.Length..] ?? "";
                var hash = Field("data_hash=");
                if (!int.TryParse(Field("stream_index="), out var stream) || stream is < 0 or > 1 ||
                    !long.TryParse(Field("dts="), CultureInfo.InvariantCulture, out var dts) ||
                    !long.TryParse(Field("pts="), CultureInfo.InvariantCulture, out _) ||
                    !long.TryParse(Field("duration="), CultureInfo.InvariantCulture, out var duration) ||
                    dts is < -1_000_000_000_000 or > 1_000_000_000_000 || duration is <= 0 or > 1_000_000_000 ||
                    hash.Length != 71 || !hash.StartsWith("SHA256:", StringComparison.Ordinal) ||
                    states[stream] is { } last && last >= dts || ++counts[stream] > 4_000_000)
                { invalid = true; return; }
                states[stream] = dts;
                ranges[stream] = new(ranges[stream]?.Start ?? dts, dts + duration);
                digest.Add(stream, hash);
            }), token).ConfigureAwait(false);
        if (!result.IsSuccess || invalid || counts.Any(count => count == 0))
            throw new PlaylistJoinException("Join.Verification", position, "timestamps");
        return [ranges[0]!, ranges[1]!];
    }

    private static string Value(JsonElement element, string key) => element.TryGetProperty(key, out var value)
        ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.GetRawText() : "";

    private sealed class PacketDigest : IDisposable
    {
        private readonly IncrementalHash[] hashes = [IncrementalHash.CreateHash(HashAlgorithmName.SHA256), IncrementalHash.CreateHash(HashAlgorithmName.SHA256)];
        private readonly int[] counts = new int[2];
        internal void Add(int stream, string hash)
        {
            hashes[stream].AppendData(Encoding.ASCII.GetBytes(hash));
            counts[stream]++;
        }
        internal (string Video, string Audio, int VideoCount, int AudioCount) Take() =>
            (Convert.ToHexString(hashes[0].GetHashAndReset()), Convert.ToHexString(hashes[1].GetHashAndReset()), counts[0], counts[1]);
        public void Dispose()
        {
            foreach (var hash in hashes) hash.Dispose();
        }
    }
}
