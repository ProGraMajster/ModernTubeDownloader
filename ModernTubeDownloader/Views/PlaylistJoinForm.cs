using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed record PlaylistJoinChoice(PlaylistJoinPart Part, string Caption, DownloadQueueItem? NewSource = null,
    string? Path = null, long? Bytes = null, double? Seconds = null, string? DownloadDirectory = null)
{
    public override string ToString() => Caption;
}

internal sealed class PlaylistJoinRow(int position, string title, IReadOnlyList<PlaylistJoinChoice> choices, string? problem = null)
{
    internal int Position { get; } = position;
    internal string Title { get; } = title;
    internal IReadOnlyList<PlaylistJoinChoice> Choices { get; } = choices;
    internal string? Problem { get; } = problem;
    internal PlaylistJoinChoice? Choice { get; set; } = choices.Count == 1 ? choices[0] : null;
    internal bool Included { get; set; } = true;
}

internal sealed class PlaylistJoinForm : Form
{
    private const int PageSize = 50;
    private readonly AppServices services;
    private readonly Guid import;
    private readonly string playlistId;
    private readonly string title;
    private readonly bool readOnly;
    private readonly bool canChooseRows;
    private readonly List<PlaylistJoinRow> rows;
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly ListBox parts = new() { AccessibleAutomationId = "JoinParts", ItemHeight = 29 };
    private readonly ComboBox variants = new() { AccessibleAutomationId = "JoinVariants" };
    private readonly TextBox name = new AppThemeTextBox { AccessibleAutomationId = "JoinFileName" };
    private readonly Button up = new() { AccessibleAutomationId = "JoinUp" }, down = new() { AccessibleAutomationId = "JoinDown" };
    private readonly Button toggle = new() { AccessibleAutomationId = "JoinTogglePart" };
    private readonly Button previous = new() { AccessibleAutomationId = "JoinPreviousPage" },
        next = new() { AccessibleAutomationId = "JoinNextPage" };
    private readonly Button browse = new(), review = new() { AccessibleAutomationId = "JoinReview" },
        accept = new() { AccessibleAutomationId = "JoinApprove" }, close = new();
    private readonly Label scope = AppUi.Muted(), location = AppUi.Muted(), result = AppUi.Muted(), pageStatus = AppUi.Muted();
    private readonly Label estimate = new() { AccessibleAutomationId = "JoinSpaceEstimate", Multiline = true };
    private string directory;
    private PlaylistJoinPlan? approved;
    private CancellationTokenSource? active;
    private bool binding;
    private bool closed;
    private int page;
    private int SelectedRow => parts.SelectedIndex < 0 ? -1 : page * PageSize + parts.SelectedIndex;
    private int Pages => Math.Max(1, (rows.Count + PageSize - 1) / PageSize);
    private double? probedSeconds;
    internal Guid? AddedJobId { get; private set; }

    internal PlaylistJoinForm(AppServices services, Guid import, string playlistId, string title, IEnumerable<PlaylistJoinRow> rows,
        string directory, string fileName, bool readOnly = false, string? savedStatus = null, bool chooseRows = false)
    {
        this.services = services;
        this.import = import;
        this.playlistId = playlistId;
        this.title = title;
        this.rows = rows.ToList();
        this.directory = directory;
        this.readOnly = readOnly;
        canChooseRows = chooseRows;
        var text = services.Localization;
        Text = text[readOnly ? "Join.Plan" : "Join.Action"];
        AccessibilityObject.AutomationId = "JoinPlanWindow";
        Size = new(1040, 790);
        MinimumSize = new(710, 735);
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        scope.Multiline = result.Multiline = location.Multiline = true;
        scope.Text = text["Join.Scope"];
        name.Text = fileName;
        name.AccessibleName = text["Join.Name"];
        name.ReadOnly = readOnly;
        variants.AccessibleName = text["Join.ChooseVariant"];
        foreach (var control in new Control[] { name, variants, parts }) AppUi.Input(control);
        Configure(up, "Queue.MoveUp"); Configure(down, "Queue.MoveDown"); Configure(browse, "Join.Folder");
        Configure(review, "Join.Review"); Configure(accept, "Join.Action"); Configure(close, "Common.Close");
        Configure(toggle, "Join.Include");
        Configure(previous, "Playlist.PreviousPage"); Configure(next, "Playlist.NextPage");
        AppUi.Primary(accept);
        parts.SelectedIndexChanged += (_, _) => { if (!binding) PopulateVariants(); };
        variants.SelectedIndexChanged += (_, _) =>
        {
            if (binding || SelectedRow < 0 || variants.SelectedItem is not PlaylistJoinChoice choice) return;
            this.rows[SelectedRow].Choice = choice;
            InvalidateReview();
            Rebind();
        };
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        toggle.Click += (_, _) =>
        {
            if (!canChooseRows || SelectedRow < 0 || active is not null) return;
            var row = this.rows[SelectedRow];
            row.Included = !row.Included;
            InvalidateReview();
            Rebind();
        };
        previous.Click += (_, _) => Rebind((page - 1) * PageSize);
        next.Click += (_, _) => Rebind((page + 1) * PageSize);
        name.TextChanged += (_, _) => { InvalidateReview(); UpdateActions(); };
        browse.Click += async (_, _) =>
        {
            var picker = new FolderBrowserDialog { Title = text["Join.Folder"], InitialDirectory = this.directory };
            if (await picker.ShowDialog(this) != DialogResult.OK || picker.SelectedPath is not { } target || closed) return;
            this.directory = target;
            InvalidateReview();
            UpdateActions();
        };
        review.Click += async (_, _) => await RunAsync(submit: false);
        accept.Click += async (_, _) => await RunAsync(submit: true);
        close.Click += (_, _) => { if (active is { } work) work.Cancel(); else Close(); };
        Closed += (_, _) => { closed = true; active?.Cancel(); };
        surface.Controls.AddRange([scope, parts, variants, up, down, toggle, previous, next, pageStatus, name, browse, location, estimate, result, review, accept, close]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        Rebind();
        if (savedStatus is not null) result.Text = savedStatus;
        Arrange();

        void Configure(Button button, string key) { button.Text = text[key]; AppUi.Secondary(button); }
    }

    private void Rebind(int? requestedRow = null)
    {
        var selected = Math.Clamp(requestedRow ?? SelectedRow, 0, Math.Max(0, rows.Count - 1));
        page = selected / PageSize;
        binding = true;
        try
        {
            parts.Items.Clear();
            var text = services.Localization;
            var visible = rows.Skip(page * PageSize).Take(PageSize);
            var order = rows.Take(page * PageSize).Count(row => row.Included);
            foreach (var row in visible)
            {
                var status = row.Problem is { } key ? text[key] : row.Choice?.Caption ?? text["Join.ChooseVariant"];
                var sequence = row.Included ? $"{++order}." : "–";
                parts.Items.Add($"{sequence} #{row.Position}   {row.Title}   ·   {status}");
            }
            if (rows.Count > 0) parts.SelectedIndex = selected % PageSize;
        }
        finally { binding = false; }
        PopulateVariants();
    }

    private void PopulateVariants()
    {
        binding = true;
        try
        {
            variants.Items.Clear();
            if (SelectedRow >= 0)
            {
                var row = rows[SelectedRow];
                foreach (var choice in row.Choices) variants.Items.Add(choice);
                for (var index = 0; index < row.Choices.Count; index++)
                    if (row.Choices[index] == row.Choice) variants.SelectedIndex = index;
            }
        }
        finally { binding = false; }
        UpdateActions();
    }

    private void Move(int delta)
    {
        var from = SelectedRow;
        var to = from + delta;
        if (readOnly || active is not null || from < 0 || to < 0 || to >= rows.Count) return;
        (rows[from], rows[to]) = (rows[to], rows[from]);
        InvalidateReview();
        Rebind(to);
    }

    private void InvalidateReview() { approved = null; probedSeconds = null; result.Text = ""; }

    private void UpdateActions()
    {
        var text = services.Localization;
        var ready = !readOnly && active is null;
        up.Enabled = ready && SelectedRow > 0;
        down.Enabled = ready && SelectedRow >= 0 && SelectedRow < rows.Count - 1;
        variants.Enabled = ready && variants.Items.Count > 1;
        browse.Enabled = name.Enabled = ready;
        var chosen = rows.Where(row => row.Included).ToArray();
        review.Enabled = ready && chosen.Length is >= 2 and <= PlaylistJoinPlan.MaximumParts &&
            chosen.All(row => row.Problem is null && row.Choice is not null);
        toggle.Enabled = ready && SelectedRow >= 0;
        toggle.Text = text[SelectedRow >= 0 && rows[SelectedRow].Included ? "Join.Exclude" : "Join.Include"];
        accept.Enabled = review.Enabled && approved is not null;
        location.Text = text.Get("Join.Destination", directory, name.Text);
        close.Text = text[active is null ? "Common.Close" : "Common.Cancel"];
        if (SelectedRow >= 0 && rows[SelectedRow].Choice?.Path is { } source)
            location.Text += Environment.NewLine + source;
        previous.Enabled = active is null && page > 0;
        next.Enabled = active is null && page + 1 < Pages;
        pageStatus.Text = $"{page + 1} / {Pages}";
        if (!readOnly && active is null) UpdateEstimate(directory, false);
    }

    private bool UpdateEstimate(string destination, bool enforce)
    {
        var text = services.Localization;
        var choices = rows.Where(row => row.Included).Select(row => row.Choice).ToArray();
        var unknown = text["Common.NotAvailable"];
        var duration = probedSeconds ?? (choices.All(choice => choice?.Seconds is >= 0)
            ? choices.Sum(choice => choice!.Seconds!.Value) : (double?)null);
        var known = choices.Select(choice => choice?.Part.Receipt?.Bytes ?? choice?.Bytes).ToArray();
        var pending = choices.Where(choice => choice?.Part.Receipt is null).ToArray();
        string Bytes(long bytes) => DashboardStyle.Bytes(bytes);
        string Quantity(long value, int missing, bool estimated) => (estimated ? "≈ " : "") + Bytes(value) +
            (missing > 0 ? " + " + unknown : "");
        var lines = new List<string>();
        try
        {
            var total = PlaylistJoinSpace.InputBytes(known.OfType<long>().Where(bytes => bytes >= 0));
            lines.Add(text.Get("Join.SelectionFacts", choices.Length, duration is { } seconds && double.IsFinite(seconds)
                ? TimeSpan.FromSeconds(Math.Min(seconds, TimeSpan.MaxValue.TotalSeconds - 1)).ToString("c", text.Culture) : unknown,
                Quantity(total, known.Count(value => value is null), pending.Length > 0)));
            if (pending.Length > 0)
                lines.Add(text.Get("Join.PendingBytes", Quantity(PlaylistJoinSpace.InputBytes(pending.Select(choice => choice?.Bytes).OfType<long>()),
                    pending.Count(choice => choice?.Bytes is null), true)));
            if (duration is { } knownSeconds) PlaylistJoinSpace.CheckDuration(knownSeconds);
            var downloads = pending.OfType<PlaylistJoinChoice>().Where(choice => choice.Bytes is > 0)
                .Select(choice => new StorageAllocation(choice.DownloadDirectory ?? services.Settings.Current.FinalOutputDirectory, choice.Bytes!.Value)).ToArray();
            var (volumes, workMinimum) = services.PlaylistJoin.PreviewSpace(destination, total, downloads);
            foreach (var volume in volumes)
                lines.Add(text.Get("Join.VolumeSpace", System.IO.Path.GetPathRoot(volume.Directory) ?? volume.Directory,
                    Quantity(volume.Required, known.Count(value => value is null), true),
                    volume.Free is { } free ? Bytes(free) : unknown, Bytes(volume.Others)));
            if (volumes.FirstOrDefault(volume => volume.Insufficient) is { } shortage)
            {
                var work = volumes[0] == shortage && shortage.Free < workMinimum + shortage.Others;
                var output = services.Queue.Storage.SameVolume(destination, shortage.Directory);
                lines.Add(text[work ? "Join.WorkSpace" : output ? "Join.OutputSpace" : "Storage.LowSpace"]);
                if (enforce) approved = null;
                return false;
            }
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or PlaylistJoinException)
        {
            lines.Add(text[error is PlaylistJoinException join ? join.Message : "Join.Access"]);
            if (enforce) approved = null;
            return false;
        }
        finally { estimate.Text = string.Join(Environment.NewLine, lines); }

    }

    private async Task RunAsync(bool submit)
    {
        if (readOnly || active is not null || submit && approved is null) return;
        using var request = new CancellationTokenSource();
        active = request;
        UpdateActions();
        var text = services.Localization;
        try
        {
            if (submit)
            {
                if (!UpdateEstimate(approved!.Directory, true)) return;
                var sources = rows.Where(row => row.Included).Select(row => row.Choice?.NewSource).OfType<DownloadQueueItem>().ToArray();
                AddedJobId = await services.Queue.AddPlaylistJoinAsync(title, approved!, sources, request.Token);
                if (!closed) DialogResult = DialogResult.Yes;
                return;
            }
            approved = null;
            var plan = new PlaylistJoinPlan(import, playlistId, DownloadOutputPolicy.NormalizeDirectory(directory),
                name.Text.Trim(), [.. rows.Where(row => row.Included)
                    .Select(row => row.Choice?.Part ?? throw new PlaylistJoinException("Join.ChooseVariant", row.Position))]);
            PlaylistJoinService.Validate(plan);
            if (!UpdateEstimate(plan.Directory, true)) return;
            PlaylistJoinMedia? first = null;
            var count = 0;
            var localSeconds = 0d;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
            deadline.CancelAfter(PlaylistJoinSpace.LocalWorkTimeout);
            foreach (var part in plan.Parts.Where(part => part.Receipt is not null))
            {
                var media = await services.PlaylistJoin.PreviewInputAsync(services.PlaylistJoin.Resolve(plan, part), deadline.Token);
                if (first?.Differences(media) is { Length: > 0 } differences)
                    throw new PlaylistJoinException("Join.Incompatible", part.Position, string.Join(", ", differences));
                first ??= media;
                localSeconds += media.Seconds;
                count++;
            }
            var pendingSeconds = rows.Where(row => row.Included && row.Choice?.Part.Receipt is null).Select(row => row.Choice?.Seconds).ToArray();
            if (pendingSeconds.All(seconds => seconds is not null)) probedSeconds = localSeconds + pendingSeconds.OfType<double>().Sum();
            if (!UpdateEstimate(plan.Directory, true)) return;
            approved = plan;
            if (!closed) result.Text = text.Get("Join.ReviewResult", count, plan.Parts.Length - count);
        }
        catch (OperationCanceledException) { if (!closed) result.Text = text[request.IsCancellationRequested ? "Expert.Cancelled" : "Expert.Timeout"]; }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            if (!submit) approved = null;
            if (!closed) result.Text = error is PlaylistJoinException join
                ? text[join.Message] + (join.Details is { } details ? " · " + details : "")
                : text[error.Message.StartsWith("OutputOptions.", StringComparison.Ordinal) ? error.Message :
                    error is InvalidOperationException ? "Join.Tools" : "Join.Access"];
        }
        finally { active = null; if (!closed) UpdateActions(); }
    }

    private void Arrange()
    {
        var width = Math.Max(675, surface.ClientSize.Width);
        var height = Math.Max(680, surface.ClientSize.Height);
        scope.SetBounds(18, 12, width - 36, 68);
        parts.SetBounds(18, 86, width - 36, height - 511);
        var y = parts.Bottom + 8;
        up.SetBounds(18, y, 100, 34); down.SetBounds(126, y, 100, 34);
        toggle.SetBounds(234, y, 142, 34);
        var variantLeft = canChooseRows ? 384 : 234;
        variants.SetBounds(variantLeft, y, width - variantLeft - 18, 34);
        y += 42;
        previous.SetBounds(18, y, 120, 32);
        pageStatus.SetBounds(151, y, 75, 30);
        next.SetBounds(234, y, 120, 32);
        y += 38;
        name.SetBounds(18, y, width - 246, 34);
        browse.SetBounds(width - 218, y, 200, 34);
        location.SetBounds(18, y + 39, width - 36, 58);
        estimate.SetBounds(18, location.Bottom + 4, width - 36, 128);
        result.SetBounds(18, estimate.Bottom + 4, width - 36, 48);
        review.SetBounds(18, height - 55, 185, 36);
        accept.SetBounds(212, height - 55, 225, 36);
        close.SetBounds(width - 146, height - 55, 128, 36);
        up.Visible = down.Visible = browse.Visible = review.Visible = accept.Visible = !readOnly;
        toggle.Visible = canChooseRows && !readOnly;
        previous.Visible = next.Visible = pageStatus.Visible = Pages > 1;
        estimate.Visible = !readOnly;
    }
}
