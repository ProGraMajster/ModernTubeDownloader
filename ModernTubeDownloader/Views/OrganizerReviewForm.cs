using ModernFormsNext;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class OrganizerReviewForm : Form
{
    private readonly HashSet<MissingMediaChoice> missingSelection = [];
    internal IReadOnlySet<MissingMediaChoice> MissingSelection => missingSelection;
    internal bool AcceptedMissingUncertainty { get; private set; }

    internal OrganizerReviewForm(AppServices services, OrganizerBulkReview review)
        : this(services, "Organizer.Review", MoveFacts(services, review), "Organizer.ConfirmAction",
            "OrganizerConfirmMove", "OrganizerMoveReviewFacts", "OrganizerConfirmAction", canConfirm: true)
    {
    }

    internal OrganizerReviewForm(AppServices services, MissingMediaReview review)
    {
        var text = services.Localization;
        Text = text["Organizer.MissingReview"];
        Size = new(900, 600);
        MinimumSize = new(570, 460);
        AccessibilityObject.AutomationId = "OrganizerConfirmMissing";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        var panel = new Panel { Dock = DockStyle.Fill };
        ExperienceVisual.Surface(panel);
        var notices = new List<string>();
        if (review.Coverage.HasFlag(MissingMediaCoverage.ScanIncomplete))
            notices.Add(text["Organizer.Source"] + " · " + text["Organizer.MissingIncomplete"]);
        if (review.Coverage.HasFlag(MissingMediaCoverage.HistoryUnavailable))
            notices.Add(text["History.UnavailableTitle"]);
        if (review.Coverage.HasFlag(MissingMediaCoverage.QueueUnavailable))
            notices.Add(text["Queue.Batch.Blocked"]);
        if (notices.Count == 0) notices.Add(text["Organizer.MissingScopeNotice"]);
        var facts = new AppThemeTextBox
        {
            MultiLine = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, TextAlign = ContentAlignment.TopLeft,
            AccessibleAutomationId = "OrganizerMissingReviewFacts",
            Text = string.Join(Environment.NewLine,
                new[] { text.Get("Organizer.MissingCounts", review.Count - review.Potential, review.AlreadyPresent, review.Uncertain),
                    text.Get("Organizer.MissingInventory", review.Potential, review.Unidentified.Count, review.Duplicates) }.Concat(notices))
        };
        AppUi.Input(facts);
        AppTypography.Bind(facts, 11);
        var scope = new ComboBox { AccessibleName = text["Organizer.MissingReview"], AccessibleAutomationId = "OrganizerMissingCategory" };
        AppUi.Input(scope);
        var rows = new ListBox { ItemHeight = AppTypography.TextHeight(26), AccessibleName = text["Organizer.MissingReview"],
            AccessibleAutomationId = "OrganizerMissingRows" };
        AppUi.BindBackground(rows, AppThemeTokens.Surface);
        AppUi.BindForeground(rows);
        AppTypography.Bind(rows, 11);
        var detail = new AppThemeTextBox
        {
            MultiLine = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, TextAlign = ContentAlignment.TopLeft,
            AccessibleAutomationId = "OrganizerMissingDetail", AccessibleName = text["Organizer.MissingReview"]
        };
        AppUi.Input(detail);
        AppTypography.Bind(detail, 11);
        var consent = new CheckBox { Text = text["Organizer.MissingConsent"], Visible = review.Potential > 0,
            AccessibleAutomationId = "OrganizerAcceptUncertainty" };
        AppUi.BindForeground(consent);
        AppTypography.Bind(consent, 11);
        var toggle = new DashboardButton { Text = text["Organizer.MissingToggle"], AccessibleAutomationId = "OrganizerToggleMissing" };
        var confirm = new DashboardButton { Text = text["Organizer.PrepareMissing"], AccessibleAutomationId = "OrganizerConfirmMissingAction" };
        var cancel = new DashboardButton { Text = text["Common.Cancel"], AccessibleAutomationId = "OrganizerCancelAction" };
        ExperienceVisual.Action(toggle);
        ExperienceVisual.Action(confirm, true);
        ExperienceVisual.Action(cancel);
        var candidates = review.Lists.SelectMany(list => list.Entries.Select(entry =>
        {
            var choice = new MissingMediaChoice(list.ListIndex, entry.Source.Id);
            if (!entry.Potential) missingSelection.Add(choice);
            var title = string.IsNullOrWhiteSpace(entry.Source.Title) ? entry.Source.Url : entry.Source.Title;
            return new MissingRow(title, string.Join(Environment.NewLine, entry.Source.Url,
                text.Get("Organizer.ListLabel", list.Name), list.Destination, text["Quality." + entry.Quality],
                text["Container." + entry.Container], entry.Source.Range.DisplayText, list.Preset.Name), choice);
        })).ToArray();
        var needsConsent = review.Lists.SelectMany(list => list.Entries.Where(entry => entry.Potential)
            .Select(entry => new MissingMediaChoice(list.ListIndex, entry.Source.Id))).ToHashSet();
        MissingRow[][] groups = [candidates, review.Unidentified.Select(record =>
            new MissingRow(System.IO.Path.GetFileName(record.Path), record.Path + Environment.NewLine + text[record.ReasonKey])).ToArray(),
            review.Problems.Select(problem => new MissingRow(problem.Url, text[problem.ReasonKey])).ToArray()];
        scope.Items.Add(text["Organizer.MissingCandidates"]);
        scope.Items.Add(text["Organizer.UnknownRecordings"]);
        scope.Items.Add(text["Organizer.MissingProblems"]);
        MissingRow? current = null;
        void RefreshActions()
        {
            toggle.Enabled = current?.Choice is not null;
            confirm.Enabled = review.CanPrepare && missingSelection.Count > 0 &&
                (consent.Checked || !missingSelection.Overlaps(needsConsent));
        }
        void SelectRow()
        {
            current = scope.SelectedIndex >= 0 && rows.SelectedIndex >= 0 ?
                groups[scope.SelectedIndex][rows.SelectedIndex] : null;
            detail.Text = current?.Detail ??
                review.Root + " · " + text[review.Recursive ? "Organizer.Recursive" : "Organizer.ScopeFolderOnly"];
            RefreshActions();
        }
        void FillRows(int index)
        {
            rows.Items.Clear();
            if (scope.SelectedIndex >= 0)
                foreach (var row in groups[scope.SelectedIndex])
                    rows.Items.Add(row.Choice is { } choice
                        ? (missingSelection.Contains(choice) ? "☑ " : "☐ ") + row.Title : row.Title);
            if (rows.Items.Count > 0) rows.SelectedIndex = Math.Clamp(index, 0, rows.Items.Count - 1);
            SelectRow();
        }
        void Toggle()
        {
            if (current?.Choice is not { } choice) return;
            if (!missingSelection.Add(choice)) missingSelection.Remove(choice);
            rows.Items[rows.SelectedIndex] = (missingSelection.Contains(choice) ? "☑ " : "☐ ") + current.Title;
            RefreshActions();
        }
        scope.SelectedIndexChanged += (_, _) => FillRows(0);
        rows.SelectedIndexChanged += (_, _) => SelectRow();
        rows.KeyDown += (_, args) =>
        {
            if (args.KeyCode != Keys.Space || current?.Choice is null) return;
            Toggle();
            args.Handled = true;
        };
        consent.CheckedChanged += (_, _) => RefreshActions();
        toggle.Click += (_, _) => Toggle();
        confirm.Click += (_, _) =>
        {
            if (!confirm.Enabled) return;
            AcceptedMissingUncertainty = consent.Checked && missingSelection.Overlaps(needsConsent);
            DialogResult = DialogResult.Yes;
            Close();
        };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        panel.Controls.AddRange([facts, scope, rows, detail, consent, toggle, confirm, cancel]);
        Controls.Add(panel);
        void Arrange()
        {
            const int pad = 14;
            const int gap = 8;
            var width = Math.Max(1, panel.Width - pad * 2);
            var line = AppTypography.TextHeight(38);
            var paragraph = AppTypography.TextHeight(84);
            facts.SetBounds(pad, pad, width, paragraph);
            scope.SetBounds(pad, facts.Bottom + gap, width, line);
            var footer = panel.Height - pad - line;
            var third = Math.Max(1, (width - 2 * gap) / 3);
            toggle.SetBounds(pad, footer, third, line);
            confirm.SetBounds(toggle.Right + gap, footer, third, line);
            cancel.SetBounds(confirm.Right + gap, footer, third, line);
            consent.SetBounds(pad, footer - gap - line, width, line);
            var detailBottom = consent.Visible ? consent.Top : footer;
            detail.SetBounds(pad, detailBottom - gap - paragraph, width, paragraph);
            rows.SetBounds(pad, scope.Bottom + gap, width, Math.Max(1, detail.Top - scope.Bottom - 2 * gap));
        }
        scope.SelectedIndex = candidates.Length == 0 && review.Unidentified.Count > 0 ? 1 : 0;
        panel.SizeChanged += (_, _) => Arrange();
        Arrange();
    }

    private sealed record MissingRow(string Title, string Detail, MissingMediaChoice? Choice = null);

    private OrganizerReviewForm(AppServices services, string title, string body, string action, string id, string factsId,
        string confirmId, bool canConfirm)
    {
        var text = services.Localization;
        Text = text[title];
        Size = new(840, 640);
        MinimumSize = new(560, 440);
        AccessibilityObject.AutomationId = id;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        var panel = new Panel { Dock = DockStyle.Fill };
        ExperienceVisual.Surface(panel);
        var facts = new AppThemeTextBox { MultiLine = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, TextAlign = ContentAlignment.TopLeft,
            AccessibleAutomationId = factsId, Text = body };
        AppUi.Input(facts);
        AppTypography.Bind(facts, 11);
        var confirm = new DashboardButton { Text = text[action], AccessibleAutomationId = confirmId, Enabled = canConfirm };
        var cancel = new DashboardButton { Text = text["Common.Cancel"], AccessibleAutomationId = "OrganizerCancelAction" };
        ExperienceVisual.Action(confirm, true); ExperienceVisual.Action(cancel);
        confirm.Click += (_, _) => { DialogResult = DialogResult.Yes; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        panel.Controls.AddRange([facts, confirm, cancel]);
        Controls.Add(panel);
        void Arrange()
        {
            var line = AppTypography.TextHeight(40);
            var width = Math.Max(1, panel.Width - 36);
            var buttonWidth = Math.Min(width / 2 - 5, DashboardVisual.ActionWidth(confirm));
            facts.SetBounds(18, 18, width, Math.Max(40, panel.Height - line - 52));
            confirm.SetBounds(18, panel.Height - 18 - line, buttonWidth, line);
            cancel.SetBounds(confirm.Right + 10, confirm.Top, Math.Min(width - buttonWidth - 10, DashboardVisual.ActionWidth(cancel)), line);
        }
        panel.SizeChanged += (_, _) => Arrange();
        Arrange();
    }

    private static string MoveFacts(AppServices services, OrganizerBulkReview review)
    {
        var text = services.Localization;
        var reason = review.Exclusions.Select(row => $"{row.Count} · {text[row.Reason]}");
        return string.Join(Environment.NewLine, new[]
        {
            text.Get("Organizer.ConfirmMove", review.Ids.Length, review.FileCount, DashboardStyle.Bytes(review.Bytes)),
            "", text["Organizer.Destination"], string.Join(Environment.NewLine, review.Destinations), "",
            text.Get("Organizer.Excluded", review.Exclusions.Sum(row => row.Count), review.Unselected)
        }.Concat(reason));
    }
}
