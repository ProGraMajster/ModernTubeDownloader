using System.Collections.ObjectModel;
using ModernFormsNext;
using ModernFormsNext.Virtualization;
using ModernFormsNext.WindowKit.Backend.Android;
using ModernTubeDownloader.Android.Runtime;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using SkiaSharp;
using Size = System.Drawing.Size;

namespace ModernTubeDownloader.Android;

internal sealed partial class AlphaForm
{
    private QueueView? queueView;

    private Control DownloadList() => queueView = new QueueView(this);

    private enum QueueFilter { All, Active, Waiting, Complete, Problems }

    private sealed class QueueView : Panel
    {
        private readonly AlphaForm form;
        private readonly Label heading, notice, selection, feedback;
        private readonly SearchBar search;
        private readonly CollectionView list;
        private readonly Button[] filters, actions;
        private readonly Button resume;
        private readonly Dictionary<Guid, QueueRow> visible = [];
        private ObservableCollection<LocalDownloadJob> rows = [];
        private LocalQueueSnapshot current = new(false, true, null, 0, [], null);
        private QueueFilter filter;
        private string query = "";
        private Guid? selectedId;
        private long revision = -1;
        private DownloadAttempt? lastProgress;
        private bool checking;
        private bool rebinding;
        private readonly bool benchmark;

        internal QueueView(AlphaForm form, LocalQueueSnapshot? sample = null)
        {
            this.form = form;
            benchmark = sample is not null;
            BackColor = form.Surface;
            heading = form.Caption(form.L("Downloads", "Pobrane"), 22, bold: true);
            notice = form.Caption("", 11, muted: true, wrap: true);
            feedback = form.Caption("", 11, muted: true, wrap: true);
            selection = form.Caption("", 12, bold: true);
            resume = form.ActionButton(form.L("Resume queue", "Wznów kolejkę"), "ResumeQueue", primary: true);
            resume.Click += async (_, _) => await form.QueueCommandAsync(form.Queue.ResumeAsync, feedback);
            string[] labels = [form.L("All", "Wszystkie"), form.L("Active", "Aktywne"), form.L("Waiting", "Oczekujące"),
                form.L("Done", "Gotowe"), form.L("Problems", "Problemy")];
            filters = labels.Select((label, index) =>
            {
                var button = form.ActionButton(label, $"QueueFilter{(QueueFilter)index}");
                button.Click += (_, _) => { filter = (QueueFilter)index; Rebind(); };
                return button;
            }).ToArray();
            search = new SearchBar
            {
                Placeholder = form.L("Find by title", "Szukaj po tytule"), AccessibleAutomationId = "QueueSearch",
                SearchButtonText = form.L("Search", "Szukaj"), ClearButtonText = form.L("Clear", "Wyczyść"),
                IsHistoryEnabled = false
            };
            form.StyleEntry(search);
            search.SearchRequested += (_, _) => { query = search.Text.Trim(); Rebind(); };
            search.TextChanged += (_, _) =>
            {
                if (search.Text.Length == 0 && query.Length != 0) { query = ""; Rebind(); }
            };
            list = new CollectionView { BackColor = form.Card, ItemSize = new Size(280, 91), CacheItemCount = 2,
                AccessibleAutomationId = "DownloadQueue", AccessibleName = form.L("Local download queue", "Lokalna kolejka pobierania") };
            list.ItemsSource = rows;
            list.ItemTemplate = new Rows(this);
            list.ItemInvoked += (_, eventArgs) =>
            {
                if (!rebinding && eventArgs.Index >= 0 && eventArgs.Index < rows.Count)
                    SelectJob(rows[eventArgs.Index]);
            };
            actions =
            [
                Action(form.L("Up", "W górę"), "MoveEarlier", job => form.Queue.MoveAsync(job.Request.JobId, true)),
                Action(form.L("Down", "W dół"), "MoveLater", job => form.Queue.MoveAsync(job.Request.JobId, false)),
                Action(form.L("Cancel", "Anuluj"), "CancelJob", job => form.Queue.CancelAsync(job.Request.JobId,
                    job.State == DownloadJobState.Running ? job.AttemptId : null)),
                Action(form.L("Retry", "Ponów"), "RetryJob", job => form.Queue.RetryAsync(job.Request.JobId)),
                Action(form.L("Open", "Otwórz"), "OpenJob", job => OpenAsync(job, false)),
                Action(form.L("Share", "Udostępnij"), "ShareJob", job => OpenAsync(job, true)),
                Action(form.L("Check file", "Sprawdź plik"), "CheckJob", job => OpenAsync(job, null)),
                Action(form.L("Remove record", "Usuń rekord"), "RemoveJob", job => form.Queue.RemoveAsync(job.Request.JobId))
            ];
            Controls.AddRange([heading, .. filters, search, notice, resume, list, selection, .. actions, feedback]);
            SizeChanged += (_, _) => Arrange();
            form.StyleButton(filters[0], true);
            ShowActions();
            Render(sample ?? form.Queue.Snapshot);
        }

        internal void LogLayout()
        {
            var sample = list.GetVirtualizationSnapshot();
            global::Android.Util.Log.Info("MTDQueueQualification",
                $"QUEUE_LIST rows={rows.Count} realized={sample.RealizedContainerCount} created={sample.CreatedContainerCount}");
        }

        private LocalDownloadJob? SelectedJob => selectedId is Guid id ? rows.FirstOrDefault(job => job.Request.JobId == id) : null;

        private void SelectJob(LocalDownloadJob job)
        {
            if (selectedId != job.Request.JobId) SetLabel(feedback, "");
            selectedId = job.Request.JobId;
            list.SelectedIndex = IndexOf(job.Request.JobId, 0);
            ShowActions();
        }

        private Button Action(string title, string id, Func<LocalDownloadJob, Task> execute)
        {
            var button = form.ActionButton(title, id);
            button.Click += async (_, _) =>
            {
                if (SelectedJob is { } job) await form.QueueCommandAsync(() => execute(job), feedback);
            };
            return button;
        }

        internal void Render(LocalQueueSnapshot next)
        {
            current = next;
            if (next.Revision != revision)
            {
                revision = next.Revision;
                UpdateRows();
            }
            var owner = next.Progress?.Owner;
            if (lastProgress is DownloadAttempt prior && prior != owner && visible.TryGetValue(prior.JobId, out var previousRow))
                previousRow.ShowProgress(null);
            if (owner is DownloadAttempt active && visible.TryGetValue(active.JobId, out var row))
                row.ShowProgress(next.Progress);
            lastProgress = owner;

            var resumeVisible = next.Ready && next.Paused && next.Jobs.Any(job => job.State == DownloadJobState.Queued);
            var message = next.Error is { } error
                ? form.L($"Queue needs attention ({error})", $"Kolejka wymaga uwagi ({error})")
                : !next.Ready ? form.L("Opening local queue…", "Otwieranie kolejki…")
                : rows.Count == 0 ? form.L("No matching downloads", "Brak pasujących pobrań") : "";
            if (notice.Text != message) SetLabel(notice, message);
            if (resume.Visible != resumeVisible || notice.Visible != (message.Length > 0))
            {
                resume.Visible = resumeVisible;
                notice.Visible = message.Length > 0;
                Arrange();
            }
        }

        private bool Matches(LocalDownloadJob job) =>
            (query.Length == 0 || job.Request.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)) &&
            filter switch
            {
                QueueFilter.Active => DownloadJobTransitions.IsActive(job.State),
                QueueFilter.Waiting => job.State == DownloadJobState.Queued,
                QueueFilter.Complete => job.State == DownloadJobState.Completed,
                QueueFilter.Problems => job.State is DownloadJobState.Failed or DownloadJobState.Interrupted,
                _ => true
            };

        private void Rebind()
        {
            rebinding = true;
            try
            {
                list.ItemsSource = rows = new ObservableCollection<LocalDownloadJob>(current.Jobs.Where(Matches));
                list.SelectedIndex = -1;
            }
            finally { rebinding = false; }
            for (var index = 0; index < filters.Length; index++) form.StyleButton(filters[index], (int)filter == index);
            ShowActions();
            Render(current);
        }

        private void UpdateRows()
        {
            var desired = current.Jobs.Where(Matches).ToArray();
            if (rows.Count == 0)
            {
                if (desired.Length > 0) Rebind();
                return;
            }

            // Progress never enters this list. Reconcile structural changes and update each changed row once.
            var remaining = desired.Select(job => job.Request.JobId).ToHashSet();
            rebinding = true;
            try
            {
                for (var index = rows.Count - 1; index >= 0; index--)
                    if (!remaining.Contains(rows[index].Request.JobId)) rows.RemoveAt(index);
                for (var index = 0; index < desired.Length; index++)
                {
                    var item = desired[index];
                    if (index >= rows.Count) rows.Add(item);
                    else if (item.Request.JobId != rows[index].Request.JobId)
                    {
                        var old = IndexOf(item.Request.JobId, index + 1);
                        if (old < 0) rows.Insert(index, item);
                        else rows.Move(old, index);
                    }
                    var previous = rows[index];
                    if (previous.State != item.State || previous.AttemptId != item.AttemptId ||
                        previous.Updated != item.Updated || previous.Artifact != item.Artifact || previous.Error != item.Error)
                        rows[index] = item;
                }
                list.SelectedIndex = selectedId is Guid id ? IndexOf(id, 0) : -1;
            }
            finally { rebinding = false; }
            ShowActions();
        }

        private int IndexOf(Guid id, int start)
        {
            for (var index = start; index < rows.Count; index++)
                if (rows[index].Request.JobId == id) return index;
            return -1;
        }

        private void ShowActions()
        {
            var job = benchmark ? null : SelectedJob;
            var state = job?.State;
            selection.Visible = job is not null;
            if (job is not null) SetLabel(selection, job.Request.Title);
            actions[0].Visible = actions[1].Visible = state == DownloadJobState.Queued;
            actions[2].Visible = state is DownloadJobState.Queued or DownloadJobState.Running && job is { CancellationRequested: false };
            actions[3].Visible = state is DownloadJobState.Failed or DownloadJobState.Interrupted or DownloadJobState.Cancelled;
            actions[4].Visible = actions[5].Visible = actions[6].Visible = state == DownloadJobState.Completed;
            actions[7].Visible = state is not null and not (DownloadJobState.Running or DownloadJobState.Publishing);
            if (job is null) SetLabel(feedback, "");
            Arrange();
        }

        private async Task OpenAsync(LocalDownloadJob job, bool? share)
        {
            if (checking) return;
            checking = true;
            try
            {
                var path = await Task.Run(() => form.Queue.FindPublished(job.Request.JobId, checkHash: true));
                if (Disposing || SelectedJob?.Request.JobId != job.Request.JobId) return;
                if (path is null)
                    SetLabel(feedback, form.L("The verified file is missing or has changed.", "Zweryfikowany plik zniknął lub został zmieniony."));
                else if (share is null)
                    SetLabel(feedback, form.L("The file matches its recorded fingerprint.", "Plik jest zgodny z zapisanym skrótem."));
                else if (AndroidWindowKit.Current.ActivityTracker.CurrentActivity is { } activity &&
                    !VerifiedOutputProvider.Open(activity, path, share.Value,
                        share.Value ? form.L("Share file", "Udostępnij plik") : form.L("Open file", "Otwórz plik")))
                    SetLabel(feedback, form.L("No app could open the file.", "Brak aplikacji do otwarcia pliku."));
            }
            finally { checking = false; }
        }

        private void Arrange()
        {
            var width = Math.Max(0, ClientSize.Width - 24);
            var compact = ClientSize.Height < 405;
            var title = compact ? 27 : 36;
            var filterHeight = compact ? 33 : 39;
            heading.SetBounds(12, 4, width, title);
            var top = title + 7;
            for (var index = 0; index < filters.Length; index++)
                filters[index].SetBounds(12 + index * width / filters.Length, top, Math.Max(0, width / filters.Length - 3), filterHeight);
            top += filterHeight + 4;
            search.SetBounds(12, top, width, compact ? 36 : 43);
            top += compact ? 39 : 46;
            if (notice.Visible) { notice.SetBounds(12, top, width, 25); top += 26; }
            if (resume.Visible) { resume.SetBounds(12, top, width, 39); top += 42; }

            var hasSelection = selection.Visible;
            var bottom = hasSelection ? 91 : 23;
            list.SetBounds(12, top, width, Math.Max(0, ClientSize.Height - top - bottom));
            if (hasSelection)
            {
                var y = Math.Max(top, ClientSize.Height - bottom);
                selection.SetBounds(12, y, width, 24);
                var buttons = actions.Where(button => button.Visible).ToArray();
                for (var index = 0; index < buttons.Length; index++)
                    buttons[index].SetBounds(12 + index * width / buttons.Length, y + 26,
                        Math.Max(0, width / buttons.Length - 3), 38);
            }
            feedback.SetBounds(12, Math.Max(0, ClientSize.Height - 25), width, 25);
        }

        private sealed class Rows(QueueView view) : IItemContainerFactory<Control>
        {
            public Control CreateContainer() => new QueueRow(view.form, view.SelectJob);
            public void PrepareContainer(Control row, int index)
            {
                var control = (QueueRow)row;
                var job = view.rows[index];
                view.visible[job.Request.JobId] = control;
                control.Bind(job, view.current.Progress);
            }
            public void ClearContainer(Control row, int previousIndex)
            {
                var control = (QueueRow)row;
                if (control.Job is { } job && view.visible.GetValueOrDefault(job.Request.JobId) == control)
                    view.visible.Remove(job.Request.JobId);
                control.Clear();
            }
            public void DiscardContainer(Control row)
            {
                ClearContainer(row, -1);
                row.Dispose();
            }
        }
    }

    private sealed class QueueRow : Panel
    {
        private readonly AlphaForm form;
        private readonly Button title;
        private readonly Label detail, status;
        private readonly ProgressBar bar = new() { Maximum = 100, Visible = false };
        private readonly PictureBox image = new() { SizeMode = PictureBoxSizeMode.Zoom, Visible = false };
        private SKBitmap? bitmap;
        private CancellationTokenSource? imageRequest;

        internal QueueRow(AlphaForm form, Action<LocalDownloadJob> select)
        {
            this.form = form;
            BackColor = form.Card;
            Style.Border.Width = 0;
            title = form.ActionButton("", "SelectQueueJob");
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.Click += (_, _) => { if (Job is { } job) select(job); };
            foreach (var style in new[] { title.Style, title.StyleHover, title.StylePressed })
            {
                style.Border.Width = 0;
                style.Border.Color = SKColors.Transparent;
            }
            detail = form.Caption("", 10, muted: true);
            status = form.Caption("", 10, muted: true);
            Controls.AddRange([image, title, detail, status, bar]);
            SizeChanged += (_, _) => ArrangeRow();
        }

        internal LocalDownloadJob? Job { get; private set; }

        internal void Bind(LocalDownloadJob job, QueueProgress? progress)
        {
            Job = job;
            title.Text = title.AccessibleName = job.Request.Title;
            var plan = job.Request.Plan;
            var choice = job.Request.Selection == "automatic" ? form.L("Auto", "Auto") : form.L("Exact", "Dokładny");
            SetLabel(detail, string.Join(" · ", new[] { plan.Audio ? "M4A" : form.L("Video", "Wideo"),
                $"{choice} {plan.Format}", job.Request.Resolution }.Where(value => value is not null)));
            ShowProgress(progress);
            if (job.Request.Thumbnail is { } address)
            {
                imageRequest = CancellationTokenSource.CreateLinkedTokenSource(form.lifetime.Token);
                imageRequest.CancelAfter(TimeSpan.FromSeconds(6));
                _ = LoadImageAsync(new Uri(address), imageRequest.Token);
            }
        }

        internal void Clear()
        {
            Job = null;
            AccessibleName = "";
            bar.Visible = false;
            imageRequest?.Cancel();
            imageRequest?.Dispose();
            imageRequest = null;
            image.Image = null;
            image.Visible = false;
            bitmap?.Dispose();
            bitmap = null;
            ArrangeRow();
        }

        internal void ShowProgress(QueueProgress? progress)
        {
            if (Job is not { } job) return;
            var active = progress?.Owner == new DownloadAttempt(job.Request.JobId, job.AttemptId ?? Guid.Empty) ? progress : null;
            var phase = active?.Phase;
            var transfer = phase == RuntimeStage.Downloading ? active?.Transfer : null;
            var text = job.State switch
            {
                DownloadJobState.Queued => form.L("Waiting", "Oczekuje"),
                DownloadJobState.Running when job.CancellationRequested => form.L("Cancelling", "Anulowanie"),
                DownloadJobState.Running => form.StageText(phase ?? RuntimeStage.Preparing),
                DownloadJobState.Publishing => form.L("Publishing", "Publikowanie"),
                DownloadJobState.Completed => form.L("Verified", "Zweryfikowano") +
                    (job.Artifact?.Bytes is long bytes ? $" · {ByteCount(bytes)}" : ""),
                DownloadJobState.Interrupted => form.L("Interrupted", "Przerwano") + FormatError(job.Error),
                DownloadJobState.Cancelled => form.L("Cancelled", "Anulowano"),
                _ => (job.Failure == DownloadFailure.Timeout ? form.L("Timed out", "Przekroczono limit")
                    : form.L("Failed", "Niepowodzenie")) + FormatError(job.Error)
            };
            if (transfer is not null)
            {
                var total = transfer.Total is > 0 ? $" / {ByteCount(transfer.Total.Value)}" : form.L(" / unknown", " / nieznany");
                var speed = transfer.BytesPerSecond is > 0 ? $" · {ByteCount(transfer.BytesPerSecond.Value)}/s" : "";
                var eta = transfer.SecondsRemaining is >= 0 and < 86400
                    ? $" · ETA {TimeSpan.FromSeconds(transfer.SecondsRemaining.Value):g}" : "";
                text += $" · {ByteCount(transfer.Bytes)}{total}{speed}{eta}";
            }
            SetLabel(status, text);
            AccessibleName = $"{job.Request.Title} · {text}";
            bar.Visible = transfer?.Percent is not null;
            bar.Value = transfer?.Percent ?? 0;
        }

        private static string FormatError(string? code) => string.IsNullOrEmpty(code) ? "" : $" · {code}";

        private void ArrangeRow()
        {
            var left = image.Visible ? 69 : 8;
            var width = Math.Max(0, Width - left - 8);
            image.SetBounds(7, 11, 55, 53);
            title.SetBounds(left, 3, width, 26);
            detail.SetBounds(left, 29, width, 18);
            status.SetBounds(left, 48, width, 24);
            bar.SetBounds(left, 75, width, 9);
        }

        private async Task LoadImageAsync(Uri address, CancellationToken token)
        {
            SKBitmap? decoded = null;
            try
            {
                decoded = await Task.Run(() => DownloadThumbnailAsync(address, token), token).ConfigureAwait(false);
                if (decoded is null) return;
                await AndroidWindowKit.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || Disposing) return;
                    bitmap = decoded;
                    image.Image = decoded;
                    image.Visible = true;
                    ArrangeRow();
                    decoded = null;
                }, token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException) { }
            finally { decoded?.Dispose(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Clear();
            base.Dispose(disposing);
        }
    }
}
