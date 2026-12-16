using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed record PlaylistJoinChoice(PlaylistJoinPart Part, string Caption, DownloadQueueItem? NewSource = null,
    string? Path = null, string? Status = null)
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
    private readonly Button browse = new(), review = new() { AccessibleAutomationId = "JoinReview" },
        accept = new() { AccessibleAutomationId = "JoinApprove" }, close = new();
    private readonly Label scope = AppUi.Muted(), location = AppUi.Muted(), result = AppUi.Muted();
    private string directory;
    private PlaylistJoinPlan? approved;
    private CancellationTokenSource? active;
    private bool binding;
    private bool closed;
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
        Size = new(1040, 670);
        MinimumSize = new(710, 620);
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
        AppUi.Primary(accept);
        parts.SelectedIndexChanged += (_, _) => { if (!binding) PopulateVariants(); };
        variants.SelectedIndexChanged += (_, _) =>
        {
            if (binding || parts.SelectedIndex < 0 || variants.SelectedItem is not PlaylistJoinChoice choice) return;
            this.rows[parts.SelectedIndex].Choice = choice;
            InvalidateReview();
            Rebind();
        };
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        toggle.Click += (_, _) =>
        {
            if (!canChooseRows || parts.SelectedIndex < 0 || active is not null) return;
            var row = this.rows[parts.SelectedIndex];
            row.Included = !row.Included;
            InvalidateReview();
            Rebind();
        };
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
        surface.Controls.AddRange([scope, parts, variants, up, down, toggle, name, browse, location, result, review, accept, close]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        Rebind();
        if (savedStatus is not null) result.Text = savedStatus;
        Arrange();

        void Configure(Button button, string key) { button.Text = text[key]; AppUi.Secondary(button); }
    }

    private void Rebind()
    {
        var selected = Math.Max(0, parts.SelectedIndex);
        binding = true;
        try
        {
            parts.Items.Clear();
            var text = services.Localization;
            var order = 0;
            foreach (var row in rows)
            {
                var status = row.Problem is { } key ? text[key] : row.Choice?.Caption ?? text["Join.ChooseVariant"];
                var sequence = row.Included ? $"{++order}." : "–";
                parts.Items.Add($"{sequence} #{row.Position}   {row.Title}   ·   {status}");
            }
            if (rows.Count > 0) parts.SelectedIndex = Math.Min(selected, rows.Count - 1);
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
            if (parts.SelectedIndex >= 0)
            {
                var row = rows[parts.SelectedIndex];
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
        var from = parts.SelectedIndex;
        var to = from + delta;
        if (readOnly || active is not null || from < 0 || to < 0 || to >= rows.Count) return;
        (rows[from], rows[to]) = (rows[to], rows[from]);
        InvalidateReview();
        Rebind();
        parts.SelectedIndex = to;
    }

    private void InvalidateReview() { approved = null; result.Text = ""; }

    private void UpdateActions()
    {
        var text = services.Localization;
        var ready = !readOnly && active is null;
        up.Enabled = ready && parts.SelectedIndex > 0;
        down.Enabled = ready && parts.SelectedIndex >= 0 && parts.SelectedIndex < rows.Count - 1;
        variants.Enabled = ready && variants.Items.Count > 1;
        browse.Enabled = name.Enabled = ready;
        var chosen = rows.Where(row => row.Included).ToArray();
        review.Enabled = ready && chosen.Length is >= 2 and <= PlaylistJoinPlan.MaximumParts &&
            chosen.All(row => row.Problem is null && row.Choice is not null);
        toggle.Enabled = ready && parts.SelectedIndex >= 0;
        toggle.Text = text[parts.SelectedIndex >= 0 && rows[parts.SelectedIndex].Included ? "Join.Exclude" : "Join.Include"];
        accept.Enabled = review.Enabled && approved is not null;
        location.Text = text.Get("Join.Destination", directory, name.Text);
        close.Text = text[active is null ? "Common.Close" : "Common.Cancel"];
        if (parts.SelectedIndex >= 0 && rows[parts.SelectedIndex].Choice?.Path is { } source)
            location.Text += Environment.NewLine + source;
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
            PlaylistJoinMedia? first = null;
            var count = 0;
            foreach (var part in plan.Parts.Where(part => part.Receipt is not null))
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                var media = await services.PlaylistJoin.PreviewInputAsync(services.PlaylistJoin.Resolve(plan, part), deadline.Token);
                if (first?.Differences(media) is { Length: > 0 } differences)
                    throw new PlaylistJoinException("Join.Incompatible", part.Position, string.Join(", ", differences));
                first ??= media;
                count++;
            }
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
        var height = Math.Max(570, surface.ClientSize.Height);
        scope.SetBounds(18, 12, width - 36, 68);
        parts.SetBounds(18, 86, width - 36, height - 343);
        var y = parts.Bottom + 8;
        up.SetBounds(18, y, 100, 34); down.SetBounds(126, y, 100, 34);
        toggle.SetBounds(234, y, 142, 34);
        var variantLeft = canChooseRows ? 384 : 234;
        variants.SetBounds(variantLeft, y, width - variantLeft - 18, 34);
        y += 42;
        name.SetBounds(18, y, width - 246, 34);
        browse.SetBounds(width - 218, y, 200, 34);
        location.SetBounds(18, y + 39, width - 36, 58);
        result.SetBounds(18, location.Bottom + 4, width - 36, 58);
        review.SetBounds(18, height - 55, 185, 36);
        accept.SetBounds(212, height - 55, 225, 36);
        close.SetBounds(width - 146, height - 55, 128, 36);
        up.Visible = down.Visible = browse.Visible = review.Visible = accept.Visible = !readOnly;
        toggle.Visible = canChooseRows && !readOnly;
    }
}
