using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Views;

internal sealed partial class DownloadsView
{
    private bool joinReviewOpen;
    internal Func<PlaylistJoinForm, Form, Task<DialogResult>> ShowPlaylistJoin { get; set; } =
        (dialog, owner) => dialog.ShowDialog(owner);

    private async void PlaylistJoinRequested(object? sender, EventArgs e)
    {
        if (joinReviewOpen || playlistAdmissionPending || FindForm() is not { } owner ||
            playlistPreview.Selection is not { IsSearch: false, Playlist.IsMultiVideo: false } selection)
            return;
        joinReviewOpen = true;
        try
        {
            var ordinals = selection.SelectedOrdinals.ToArray();
            if (ordinals.Length is < 2 or > PlaylistJoinPlan.MaximumParts)
                throw new PlaylistJoinException("Join.Count");
            if (selection.Playlist.IsPartial)
                throw new PlaylistJoinException("Join.Incomplete");
            if (!playlistPreview.TryGetRange(out var range, out var error))
            {
                playlistPreview.SetFeedback(text[error!]);
                return;
            }
            if (!CanQueueWithEnhancements(range, out var enhancementError))
            {
                playlistPreview.SetFeedback(enhancementError);
                return;
            }
            var effective = explicitEnhancements ? currentMedia : preparedPreset?.Media;
            if (stagedInputs is not null || effective?.Workflow?.Selection?.BreakPerInput is not null)
                throw new PlaylistJoinException("Join.Incomplete");
            var playlist = selection.Playlist;
            var id = string.IsNullOrWhiteSpace(playlist.Id) ? playlist.SourceUrl : playlist.Id;
            var candidates = DownloadPreparation.PreparePlaylist(selection, playlistPreview.SelectedPreset,
                playlistPreview.SelectedContainer, range, currentSubtitles, currentSponsorBlock, preparedPreset,
                currentSubtitleLevel, currentMedia, explicitEnhancements)
                .GroupBy(item => item.PlaylistIndex ?? 0).ToDictionary(group => group.Key, group => group.First());
            var entries = ordinals.Select(index => playlist.Entries[index]).ToArray();
            var repeats = entries.GroupBy(row => row.SourceUrl).Where(group => group.Count() > 1)
                .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
            var archives = effective?.Workflow?.Archive is { Mode: DownloadArchiveMode.SkipExisting } archive
                ? await services.Archives.FindYoutubeIdsAsync(archive.Name, entries.Where(row => LocalVodSearch.IsYoutubeUrl(
                    DownloadOutputArtifacts.CanonicalSource(row.SourceUrl), row.Id)).Select(row => row.Id), lifetimeCancellation.Token)
                : [];
            if (disposed || !ReferenceEquals(playlistPreview.Selection, selection)) return;
            var history = services.History.Snapshot().Where(row => row.PlaylistId == id && !row.IsPlaylistJoin).ToLookup(row => row.PlaylistIndex);
            var existing = services.Queue.Snapshot().Where(row => row.PlaylistId == id && row.PlaylistJoin is null).ToLookup(row => row.PlaylistIndex);
            var reviews = new List<PlaylistJoinRow>();
            foreach (var ordinal in ordinals)
            {
                var row = playlist.Entries[ordinal];
                var position = row.PlaylistIndex;
                var problem = selection.CheckAt(ordinal).KnownNoFormats || row.MetadataOnly ? "Join.NoFormats" :
                    repeats.Contains(row.SourceUrl) ? "Join.DuplicatePart" :
                    !row.IsAvailable || string.IsNullOrWhiteSpace(row.Id) ? "Join.Missing" :
                    playlistPreview.ScopeAt(ordinal) switch
                    {
                        SelectionDisposition.Limit => "Join.Limit",
                        SelectionDisposition.Rejected or SelectionDisposition.Break or SelectionDisposition.OutsideScope => "Join.Filtered",
                        SelectionDisposition.Unknown => "Join.Unverified",
                        _ => null
                    };
                var options = new List<PlaylistJoinChoice>();
                if (problem is null)
                {
                    options.AddRange(history[position].Where(item => item.VideoId == row.Id && item.SourceUrl == row.SourceUrl)
                        .Select(ExistingJoinChoice).OfType<PlaylistJoinChoice>());
                    foreach (var item in existing[position].Where(item => item.VideoId == row.Id && item.SourceUrl == row.SourceUrl &&
                        item.Status is DownloadStatus.Queued or DownloadStatus.Waiting or DownloadStatus.DownloadingAudio or
                            DownloadStatus.DownloadingVideo or DownloadStatus.Merging or DownloadStatus.Finalizing))
                        options.Add(new(new(position, JoinTitle(row.Title), row.Id, row.SourceUrl, item.Id, item.JobSessionId,
                            PlaylistJoinService.Variant(item), null), text["Join.PendingPart"] + " · " + item.QualityPresetId,
                            Bytes: row.Bytes ?? row.EstimatedBytes, Seconds: item.DurationSeconds, DownloadDirectory: item.OutputDirectory));
                    if (options.Count == 0 && archives.Contains(row.Id)) problem = "Join.Archived";
                    else if (options.Count == 0 && candidates.TryGetValue(position, out var item))
                    {
                        item.VerifyForPlaylistJoin = true;
                        options.Add(new(new(position, JoinTitle(row.Title), row.Id, row.SourceUrl, item.Id, item.JobSessionId,
                            PlaylistJoinService.Variant(item), null), text["Join.DownloadPart"] + " · " + item.QualityPresetId, item,
                            Bytes: row.Bytes ?? row.EstimatedBytes, Seconds: item.DurationSeconds, DownloadDirectory: item.OutputDirectory));
                    }
                    else if (options.Count == 0) problem = "Join.Unverified";
                }
                reviews.Add(new(position, JoinTitle(row.Title), options, problem));
            }
            await ShowJoinReviewAsync(owner, selection.ImportId, id, playlist.Title, reviews);
        }
        catch (OperationCanceledException) when (lifetimeCancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is InvalidDataException or IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (!disposed) playlistPreview.SetFeedback(text[error is PlaylistJoinException ? error.Message : "Join.Invalid"]);
        }
        finally { joinReviewOpen = false; }
    }

    private async Task OpenCompletedJoinAsync(Guid id)
    {
        if (joinReviewOpen || FindForm() is not { } owner || services.Queue.Find(id) is not
            { PlaylistImportId: { } import, PlaylistId: { } playlist, PlaylistJoin: null } source)
            return;
        joinReviewOpen = true;
        try
        {
            var rows = BuildCompletedJoinRows(import, playlist, services.History.Snapshot(), services.Queue.Snapshot());
            await ShowJoinReviewAsync(owner, import, playlist, source.PlaylistTitle ?? source.Title, rows, chooseRows: true);
        }
        finally { joinReviewOpen = false; }
    }

    private IReadOnlyList<PlaylistJoinRow> BuildCompletedJoinRows(Guid import, string playlist,
        IReadOnlyList<DownloadHistoryEntry> history, IReadOnlyList<DownloadQueueItem> queue)
    {
        var completed = history.Where(row => row.PlaylistImportId == import && row.PlaylistId == playlist && !row.IsPlaylistJoin && row.PlaylistIndex.HasValue)
            .ToLookup(row => row.PlaylistIndex!.Value);
        var current = queue.Where(row => row.PlaylistImportId == import && row.PlaylistId == playlist && row.PlaylistJoin is null && row.PlaylistIndex.HasValue)
            .ToLookup(row => row.PlaylistIndex!.Value);
        return completed.Select(group => group.Key).Concat(current.Select(group => group.Key)).Distinct().Order().Select(position =>
        {
            var jobs = current[position].ToArray();
            var options = completed[position].Select(ExistingJoinChoice).OfType<PlaylistJoinChoice>().ToArray();
            var title = completed[position].FirstOrDefault()?.Title ?? jobs.First().Title;
            var problem = options.Length == 0 ? jobs.Any(job => job.StatusMessageKey == "Archive.Existing") ? "Join.Archived" :
                jobs.Any(job => job.Status == DownloadStatus.Cancelled) ? "Join.PartCancelled" :
                jobs.Any(job => job.Status is DownloadStatus.Failed or DownloadStatus.Partial) ? "Join.PartFailed" :
                completed[position].Any() ? "Join.Unverified" : "Join.Waiting" : null;
            return new PlaylistJoinRow(position, JoinTitle(title), options, problem) { Included = completed.Count <= PlaylistJoinPlan.MaximumParts && options.Length > 0 };
        }).ToArray();
    }

    private PlaylistJoinChoice? ExistingJoinChoice(DownloadHistoryEntry row)
    {
        if (row is not { PlaylistIndex: { } position, WasPartial: false, WasLiveRecording: false, IsPlaylistJoin: false } ||
            PlaylistJoinService.PrimaryReceipt(row) is not { } receipt) return null;
        var item = services.Queue.Find(row.QueueItemId);
        return new(new(position, JoinTitle(row.Title), row.VideoId, row.SourceUrl, row.QueueItemId, item?.JobSessionId,
            item is null ? null : PlaylistJoinService.Variant(item), receipt),
            $"{text["Join.Reuse"]} · {row.Quality} · {Path.GetFileName(row.FinalPath)}", Path: row.FinalPath, Seconds: row.DurationSeconds);
    }

    private async Task ShowJoinReviewAsync(Form owner, Guid import, string playlistId, string title, IReadOnlyList<PlaylistJoinRow> rows,
        bool chooseRows = false)
    {
        if (rows.Count < 2 || (!chooseRows && rows.Count > PlaylistJoinPlan.MaximumParts))
        {
            feedback.Text = text["Join.Count"];
            return;
        }
        var fileName = YtDlpOutputPolicy.Render(new("%(title)s - joined.%(ext)s"),
            new Dictionary<string, string?> { ["title"] = DownloadOutputArtifacts.PublicText(title) }, "mp4");
        var directory = preparedPreset?.Directory ?? services.Settings.Current.FinalOutputDirectory;
        using var form = new PlaylistJoinForm(services, import, playlistId, JoinTitle(title), rows, directory, fileName, chooseRows: chooseRows);
        await ShowPlaylistJoin(form, owner);
        if (!disposed && form.AddedJobId is { } job) RevealQueueItem(job);
    }

    private async Task ShowSavedJoinAsync(DownloadQueueItem job, Form owner)
    {
        if (job.PlaylistJoin is not { Parts.IsDefault: false } plan) return;
        var rows = plan.Parts.Select(part =>
        {
            try
            {
                var input = services.PlaylistJoin.Resolve(plan, part);
                return new PlaylistJoinRow(part.Position, part.Title, [new(part, text["Join.Reuse"], Path: input.Path)]);
            }
            catch (PlaylistJoinException error)
            { return new PlaylistJoinRow(part.Position, part.Title, [], error.Message); }
        });
        var status = text[job.FailureMessageKey ?? job.StatusMessageKey ?? "Join.Waiting"];
        if (job.FailureTechnicalSummary is { } facts) status += " · " + facts;
        using var form = new PlaylistJoinForm(services, plan.ImportId, plan.PlaylistId, job.Title, rows,
            plan.Directory, plan.FileName, readOnly: true, savedStatus: status);
        await ShowPlaylistJoin(form, owner);
    }

    private static string JoinTitle(string title)
    {
        var clean = DownloadOutputArtifacts.PublicText(title) ?? "";
        var count = Math.Min(400, clean.Length);
        if (count < clean.Length && char.IsHighSurrogate(clean[count - 1])) count--;
        return clean[..count];
    }
}
