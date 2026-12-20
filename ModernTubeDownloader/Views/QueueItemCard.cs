using ModernFormsNext;
using ModernFormsNext.Animations;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Utilities;
using SkiaSharp;

namespace ModernTubeDownloader.Views;

internal enum QueueItemAction
{
    Select,
    Remove,
    MoveUp,
    MoveDown,
    MoveFirst,
    MoveLast,
    Retry,
    RetryCommentExport,
    Details,
    Cancel,
    OpenFile,
    OpenFolder,
    JoinCompleted
}

internal sealed class QueueItemActionEventArgs(Guid itemId, QueueItemAction action) : EventArgs
{
    public Guid ItemId { get; } = itemId;
    public QueueItemAction Action { get; } = action;
}

internal sealed partial class QueueItemCard : UserControl
{
    private readonly ThumbnailCacheService thumbnails;
    private readonly LocalizationService text;
    private readonly PictureBox thumbnail;
    private readonly PictureBox thumbnailPlaceholder;
    private readonly Label positionBadge;
    private readonly Label title;
    private readonly Label subtitle;
    private readonly Label status;
    private readonly Label transfer;
    private readonly DashboardProgress progress;
    private readonly Button primaryAction;
    private readonly Button secondaryAction;
    private readonly Button moreAction;
    private readonly ContextMenu actionsMenu = new();
    private DownloadQueueItem? currentItem;
    private string? loadedThumbnail;
    private Guid itemId;
    private bool selected;
    private readonly CancellationTokenSource lifetimeCancellation = new();
    private CancellationTokenSource? thumbnailRequest;
    private bool disposed;

    public QueueItemCard(ThumbnailCacheService thumbnails, LocalizationService text)
    {
        this.thumbnails = thumbnails;
        this.text = text;
        Height = 150;
        Margin = new Padding(0, 0, 0, 14);
        Padding = new Padding(18);
        AppUi.Card(this);

        thumbnail = new DownloadsPictureBox { SizeMode = PictureBoxSizeMode.Zoom };
        thumbnail.Style.Border.Radius = 10;
        thumbnail.Style.Border.Width = 0;
        AppUi.BindBackground(thumbnail, AppThemeTokens.SurfaceSecondary);
        thumbnailPlaceholder = new PictureBox { Image = AppBranding.Icon, SizeMode = PictureBoxSizeMode.Zoom, Padding = new Padding(20) };
        thumbnailPlaceholder.Dock = DockStyle.Fill;
        thumbnail.Controls.Add(thumbnailPlaceholder);
        positionBadge = new Label
        {
            Visible = false,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = AppTypography.Font(10.5f, FontStyle.Bold)
        };
        AppUi.BindBackground(positionBadge, AppThemeTokens.NavigationSelected);
        AppUi.BindForeground(positionBadge, AppThemeTokens.NavigationSelectedText);
        positionBadge.Style.Border.Radius = 8;
        positionBadge.Style.Border.Width = 0;
        title = AppUi.Heading(string.Empty, 13.5f);
        subtitle = AppUi.Muted();
        status = AppUi.Muted();
        AppTypography.Bind(status, 10.5f, FontStyle.Bold);
        transfer = AppUi.Muted();
        AppTypography.Bind(transfer, 10.25f);
        transfer.TextAlign = ContentAlignment.TopRight;
        progress = new DashboardProgress { Minimum = 0, Maximum = 100 };
        primaryAction = new Button();
        secondaryAction = new Button();
        moreAction = new Button { Text = "…" };
        AppUi.Primary(primaryAction);
        AppUi.Secondary(secondaryAction);
        AppUi.Secondary(moreAction);

        primaryAction.Click += (_, _) => ExecuteAction(primaryAction.Tag);
        secondaryAction.Click += (_, _) => ExecuteAction(secondaryAction.Tag);
        moreAction.Click += (_, _) => Application.RunOnUIThread(
            () => actionsMenu.Show(
                moreAction,
                moreAction.PointToScreen(new System.Drawing.Point(0, moreAction.Height + 4))));
        Click += SelectCard;
        title.Click += SelectCard;
        subtitle.Click += SelectCard;
        status.Click += SelectCard;
        thumbnail.Click += SelectCard;
        positionBadge.Click += SelectCard;
        SizeChanged += CardSizeChanged;
        text.LanguageChanged += LanguageChanged;
        Controls.AddRange([thumbnail, title, subtitle, status, transfer, progress, primaryAction, secondaryAction, moreAction, positionBadge]);
        positionBadge.BringToFront();
        LayoutControls();
        AppTypography.RegisterLayout(this, () => { LayoutControls(); if (currentItem is not null) UpdateItem(currentItem, selected); });
        MouseEnter += (_, _) => ShowActions(true); MouseLeave += (_, _) => ShowActions(false);
        foreach (var button in new[] { primaryAction, secondaryAction, moreAction }) { button.GotFocus += (_, _) => ShowActions(true); button.MouseEnter += (_, _) => ShowActions(true); }
    }

    public event EventHandler<QueueItemActionEventArgs>? ActionRequested;

    public void SetQueuePosition(string? position)
    {
        positionBadge.Text = position ?? string.Empty;
        positionBadge.Visible = !string.IsNullOrEmpty(position);
        if (dashboard) LayoutDashboardRow();
    }

    public void UpdateItem(DownloadQueueItem item, bool isSelected)
    {
        if (dashboard && currentItem is not null && itemId != item.Id)
        {
            // A visible page slot now represents another canonical GUID. Do not
            // animate from the previous job's progress or show its thumbnail.
            progress.CancelAnimations();
            progress.Value = (int)Math.Clamp(Math.Round(item.ProgressPercent), 0, 100);
        }
        currentItem = item;
        itemId = item.Id;
        AccessibleAutomationId = $"QueueItem-{item.Id:N}";
        status.AccessibleAutomationId = $"QueueStatus-{item.Id:N}";
        positionBadge.AccessibleAutomationId = $"QueuePosition-{item.Id:N}";
        primaryAction.AccessibleAutomationId = $"QueuePrimaryAction-{item.Id:N}";
        secondaryAction.AccessibleAutomationId = $"QueueSecondaryAction-{item.Id:N}";
        moreAction.AccessibleAutomationId = $"QueueMoreAction-{item.Id:N}";
        var selectionChanged = selected != isSelected;
        selected = isSelected;
        AccessibleName = item.Title;
        if (selectionChanged && dashboard) NotifyAccessibilityClients(ModernFormsNext.Accessibility.AccessibleEvents.Selection);
        title.Text = item.Title;
        var appearance = AppearancePresentation.Current.Downloads;
        subtitle.Text = (appearance.ShowAuthor ? item.Channel + "  •  " : "") + (appearance.ShowSource ? SourcePresentation.Host(item.SourceUrl) + "  •  " : "") + $"{text[$"Quality.{QualityPreset.Find(item.QualityPresetId).Id}"]}" +
            (string.IsNullOrWhiteSpace(item.PlaylistTitle) ? string.Empty : $"  •  {text.Get("Queue.PlaylistPart", item.PlaylistTitle)}") +
            (item.RequestedRange is { Mode: MediaRangeMode.Custom } ? $"  •  {item.RequestedRange.DisplayText}" : string.Empty);
        var localizedStatus = item.Status == DownloadStatus.Waiting && item.RetryDelaySeconds > 0
            ? text.Get("Queue.Detail.RetryWaiting", item.AttemptCount + 1, item.MaximumAttempts, item.RetryDelaySeconds)
            : text[$"Status.{item.Status}"];
        if (item.Status == DownloadStatus.Completed && item.HasPostProcessingWarnings)
            localizedStatus = $"{localizedStatus}  •  {text["Queue.CompletedWithWarnings"]}";
        if (item.Status == DownloadStatus.Queued && item.ScheduledStart is { IsValid: true } scheduled)
            localizedStatus = text.Get("Live.ScheduledStart", scheduled.OriginalTime.ToString("g", text.Culture) +
                " " + scheduled.OriginalTime.ToString("zzz", System.Globalization.CultureInfo.InvariantCulture));
        if (item.Priority != DownloadPriority.Normal)
            localizedStatus = $"{localizedStatus}  •  {text["Queue.Batch.Priority"]} · {text[$"Queue.Batch.{item.Priority}"]}";
        status.Text = isSelected
            ? $"{text["Queue.Selected"]}  •  {localizedStatus}"
            : localizedStatus;
        AnimateProgressTo((int)Math.Clamp(Math.Round(item.ProgressPercent), 0, 100));
        transfer.Text = BuildTransferText(item);
        AppUi.BindForeground(status, item.Status switch
        {
            DownloadStatus.Completed => AppThemeTokens.Success,
            DownloadStatus.Failed or DownloadStatus.Cancelled or DownloadStatus.Partial => AppThemeTokens.Error,
            DownloadStatus.DownloadingVideo or DownloadStatus.DownloadingAudio or DownloadStatus.Merging or
                DownloadStatus.Finalizing => AppThemeTokens.Info,
            _ => AppThemeTokens.TextSecondary
        });
        ConfigureActions(item);
        ShowActions(selected);
        BuildContextMenu(item);
        AppUi.BindBackground(this, isSelected ? dashboard ? AppThemeTokens.RowSelected : AppThemeTokens.NavigationSelected : AppThemeTokens.Surface);

        if (dashboard) UpdateDashboardRow(item);
        if (!string.Equals(loadedThumbnail, item.ThumbnailUrl, StringComparison.Ordinal))
        {
            thumbnailRequest?.Cancel(); thumbnailRequest?.Dispose();
            thumbnailRequest = CancellationTokenSource.CreateLinkedTokenSource(lifetimeCancellation.Token);
            loadedThumbnail = item.ThumbnailUrl;
            thumbnail.Image = null;
            thumbnailPlaceholder.Visible = true;
            _ = LoadThumbnailAsync(item.ThumbnailUrl, thumbnailRequest.Token);
        }
    }

    private void LayoutControls()
    {
        if (dashboard) { LayoutDashboardRow(); return; }
        var innerWidth = Math.Max(460, Width - 36);
        var compact = innerWidth < 760;
        var appearance = AppearancePresentation.Current.Downloads;
        var density = AppearancePresentation.DensityExtra(appearance.CardDensity);
        Height = AppTypography.TextHeight((compact ? 204 : 150) + density);
        var imageWidth = AppearancePresentation.ImageWidth(appearance.ThumbnailSize, compact ? 144 : 168);
        thumbnail.Visible = imageWidth > 0; thumbnail.SetBounds(18, 18, imageWidth, imageWidth * 9 / 16);
        positionBadge.SetBounds(thumbnail.Left + 8, thumbnail.Top + 8, 34, 27);
        var infoLeft = imageWidth == 0 ? 18 : thumbnail.Right + AppearancePresentation.Spacing(16);
        var actionsWidth = compact ? 0 : 132;
        var actionsLeft = Width - 18 - actionsWidth;
        var infoRight = compact ? Width - 18 : actionsLeft - 18;
        var infoWidth = Math.Max(220, infoRight - infoLeft);
        title.SetBounds(infoLeft, 15, infoWidth, 30);
        subtitle.SetBounds(infoLeft, 47, infoWidth, 24);
        var statusWidth = Math.Max(150, infoWidth / 2);
        status.SetBounds(infoLeft, 76, statusWidth, 24);
        transfer.SetBounds(infoLeft + statusWidth, 76, Math.Max(80, infoWidth - statusWidth), 24);
        progress.SetBounds(compact ? 18 : infoLeft, compact ? 119 : 112, compact ? Width - 36 : infoWidth, 10);
        progress.Visible = appearance.Progress != ProgressPresentation.Hidden;
        progress.Height = appearance.Progress == ProgressPresentation.Compact ? 4 : 10;

        if (compact)
        {
            primaryAction.SetBounds(18, 148, 134, 40);
            secondaryAction.SetBounds(162, 148, 134, 40);
            moreAction.SetBounds(Width - 62, 148, 44, 40);
        }
        else
        {
            primaryAction.SetBounds(actionsLeft, 15, 132, 38);
            secondaryAction.SetBounds(actionsLeft, 59, 132, 38);
            moreAction.SetBounds(actionsLeft + 88, 103, 44, 34);
        }
        if (density < 0) { primaryAction.Top = Math.Max(15, primaryAction.Top + density); secondaryAction.Top = Math.Max(59, secondaryAction.Top + density); moreAction.Top += density; progress.Top += density / 2; }
        AppTypography.ReflowRows(this);
    }

    private void AnimateProgressTo(int target)
    {
        var start = progress.Value;
        if (start == target)
            return;

        if (!AppearancePresentation.Current.Global.Animations) { progress.Value = target; return; }
        progress.Animate(
            "QueueProgress",
            TimeSpan.FromMilliseconds(AppearancePresentation.AnimationMilliseconds(180)),
            eased => progress.Value = (int)Math.Round(start + ((target - start) * eased)),
            Easings.CubicOut);
    }

    private Task LoadThumbnailAsync(string? url, CancellationToken cancellationToken)
        => ThumbnailImageBinding.For(thumbnail).LoadAsync(thumbnails, url, cancellationToken,
            () => thumbnailPlaceholder.Visible = false,
            () => !disposed && string.Equals(url, loadedThumbnail, StringComparison.Ordinal));

    internal void SuspendThumbnail()
    {
        thumbnailRequest?.Cancel(); thumbnailRequest?.Dispose(); thumbnailRequest = null;
        ThumbnailImageBinding.For(thumbnail).Clear(); loadedThumbnail = null; thumbnailPlaceholder.Visible = true;
    }

    private string BuildTransferText(DownloadQueueItem item)
    {
        var parts = new List<string> { $"{item.ProgressPercent:F0}%" };
        var appearance = AppearancePresentation.Current.Downloads;
        if (appearance.ShowFileSize && item.DownloadedBytes is { } downloaded)
            parts.Add(item.TotalBytes is { } total ? $"{FormatBytes(downloaded)} / {FormatBytes(total)}" : FormatBytes(downloaded));
        if (appearance.ShowSpeed && item.SpeedBytesPerSecond is { } speed)
            parts.Add(TransferRateFormatter.Format(speed, text.Culture));
        if (appearance.ShowEta && item.Eta is { } eta)
            parts.Add(text.Get("Queue.Eta", eta.ToString(@"mm\:ss")));
        return string.Join("  ", parts);
    }

    private void ConfigureActions(DownloadQueueItem item)
    {
        primaryAction.Visible = true;
        secondaryAction.Visible = true;
        switch (item.Status)
        {
            case DownloadStatus.Queued:
                SetAction(primaryAction, text[item.PlaylistJoin is null ? "Common.Remove" : "Common.Cancel"],
                    item.PlaylistJoin is null ? QueueItemAction.Remove : QueueItemAction.Cancel);
                SetAction(secondaryAction, text[item.PlaylistJoin is null ? "Queue.MoveUp" : "Join.Plan"],
                    item.PlaylistJoin is null ? QueueItemAction.MoveUp : QueueItemAction.Details);
                break;
            case DownloadStatus.Waiting:
            case DownloadStatus.DownloadingVideo:
            case DownloadStatus.DownloadingAudio:
            case DownloadStatus.Merging:
            case DownloadStatus.Finalizing:
                SetAction(primaryAction, text["Common.Cancel"], QueueItemAction.Cancel);
                secondaryAction.Visible = false;
                break;
            case DownloadStatus.Failed:
            case DownloadStatus.Cancelled:
            case DownloadStatus.Interrupted:
                SetAction(primaryAction, text["Common.Retry"], QueueItemAction.Retry);
                SetAction(secondaryAction, text["Common.Details"], QueueItemAction.Details);
                break;
            case DownloadStatus.Partial:
                SetAction(primaryAction, item.FinalFile is null ? text["Common.Retry"] : text["Common.OpenFile"],
                    item.FinalFile is null ? QueueItemAction.Retry : QueueItemAction.OpenFile);
                SetAction(secondaryAction, text["Common.Retry"], QueueItemAction.Retry);
                break;
            case DownloadStatus.Completed:
                SetAction(primaryAction, text["Common.OpenFile"], QueueItemAction.OpenFile);
                if (DownloadArtifactPublisher.JsonRefresh.Offered(item))
                    SetAction(secondaryAction, text["Common.Details"], QueueItemAction.Details);
                else SetAction(secondaryAction, text["Common.OpenFolder"], QueueItemAction.OpenFolder);
                break;
        }
    }
    private void ShowActions(bool show)
    {
        show |= (dashboard ? AppearancePresentation.Current.ModernDashboardShell.Actions : AppearancePresentation.Current.Downloads.Actions) == ActionPresentation.Always || selected || primaryAction.Focused || secondaryAction.Focused || moreAction.Focused;
        foreach (var button in new[] { primaryAction, secondaryAction, moreAction }) button.Opacity = show ? 1 : 0;
    }

    private void BuildContextMenu(DownloadQueueItem item)
    {
        actionsMenu.Items.Clear();
        AddMenuItem(text["Common.Select"], QueueItemAction.Select);
        actionsMenu.Items.Add(new MenuSeparatorItem());
        if (item.PlaylistJoin is not null) AddMenuItem(text["Join.Plan"], QueueItemAction.Details);
        else if (item.Status == DownloadStatus.Completed && item.PlaylistImportId.HasValue)
            AddMenuItem(text["Join.Action"], QueueItemAction.JoinCompleted);
        if (item.Status == DownloadStatus.Queued)
        {
            AddMenuItem(text["Queue.MoveFirst"], QueueItemAction.MoveFirst);
            AddMenuItem(text["Queue.MoveUp"], QueueItemAction.MoveUp);
            AddMenuItem(text["Queue.MoveDown"], QueueItemAction.MoveDown);
            AddMenuItem(text["Queue.MoveLast"], QueueItemAction.MoveLast);
            actionsMenu.Items.Add(new MenuSeparatorItem());
            AddMenuItem(text[item.PlaylistJoin is null ? "Common.Remove" : "Common.Cancel"],
                item.PlaylistJoin is null ? QueueItemAction.Remove : QueueItemAction.Cancel);
        }
        else if (item.Status is DownloadStatus.Waiting or DownloadStatus.DownloadingVideo or
                 DownloadStatus.DownloadingAudio or DownloadStatus.Merging or DownloadStatus.Finalizing)
        {
            AddMenuItem(text["Common.Cancel"], QueueItemAction.Cancel);
        }
        else if (item.Status is DownloadStatus.Failed or DownloadStatus.Cancelled or DownloadStatus.Interrupted or DownloadStatus.Partial)
        {
            AddMenuItem(text["Common.Retry"], QueueItemAction.Retry);
            if (item.PlaylistJoin is null) AddMenuItem(text["Common.Details"], QueueItemAction.Details);
            if (item.FinalFile is not null)
            {
                AddMenuItem(text["Common.OpenFile"], QueueItemAction.OpenFile);
                AddMenuItem(text["Common.OpenFolder"], QueueItemAction.OpenFolder);
            }
            AddMenuItem(text["Common.Remove"], QueueItemAction.Remove);
        }
        else
        {
            AddMenuItem(text["Common.OpenFile"], QueueItemAction.OpenFile);
            AddMenuItem(text["Common.OpenFolder"], QueueItemAction.OpenFolder);
            if (DownloadArtifactPublisher.JsonRefresh.Offered(item))
                AddMenuItem(text["Common.Details"] + " · " + text["Refresh.Action"], QueueItemAction.Details);
            if (item.Status == DownloadStatus.Completed && YtDlpJobOptions.MediaForEditing(item)?.Output?.Comments == true &&
                item.Artifacts?.Any(artifact => artifact.Kind == DownloadArtifactKind.Metadata &&
                    artifact.State == DownloadArtifactState.OptionalMissing) == true)
                AddMenuItem(text["Comments.Retry"], QueueItemAction.RetryCommentExport);
        }
    }

    private void AddMenuItem(string label, QueueItemAction action)
        => actionsMenu.Items.Add(label, null, (_, _) => ActionRequested?.Invoke(this, new QueueItemActionEventArgs(itemId, action)));

    private static void SetAction(Button button, string label, QueueItemAction action)
    {
        button.Text = label;
        button.Tag = action;
    }

    private void ExecuteAction(object? tag)
    {
        if (tag is QueueItemAction action)
            ActionRequested?.Invoke(this, new QueueItemActionEventArgs(itemId, action));
    }

    private void SelectCard(object? sender, EventArgs e)
    { if (dashboard) Select(); ActionRequested?.Invoke(this, new QueueItemActionEventArgs(itemId, QueueItemAction.Select)); }

    private void CardSizeChanged(object? sender, EventArgs e) => LayoutControls();

    private void LanguageChanged(object? sender, EventArgs e)
    {
        if (currentItem is not null)
            Application.RunOnUIThread(() => UpdateItem(currentItem, selected));
    }

    private static string FormatBytes(long value)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var size = (double)Math.Max(0, value);
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:F1} {units[unit]}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            lifetimeCancellation.Cancel();
            thumbnailRequest?.Dispose();
            dashboardTips.Dispose();
            SizeChanged -= CardSizeChanged;
            text.LanguageChanged -= LanguageChanged;
            lifetimeCancellation.Dispose();
        }
        base.Dispose(disposing);
    }
}
