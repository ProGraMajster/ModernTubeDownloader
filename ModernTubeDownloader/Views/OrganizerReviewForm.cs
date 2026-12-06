using ModernFormsNext;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class OrganizerReviewForm : Form
{
    internal OrganizerReviewForm(AppServices services, OrganizerBulkReview review)
        : this(services, "Organizer.Review", MoveFacts(services, review), "Organizer.ConfirmAction",
            "OrganizerConfirmMove", "OrganizerMoveReviewFacts", "OrganizerConfirmAction", canConfirm: true)
    {
    }

    internal OrganizerReviewForm(AppServices services, MissingMediaReview review)
        : this(services, "Organizer.MissingReview", MissingFacts(services, review), "Organizer.PrepareMissing",
            "OrganizerConfirmMissing", "OrganizerMissingReviewFacts", "OrganizerConfirmMissingAction", review.Count > 0)
    {
    }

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

    private static string MissingFacts(AppServices services, MissingMediaReview review)
    {
        var text = services.Localization;
        var lines = new List<string>
        {
            text.Get("Organizer.MissingCounts", review.Count, review.AlreadyPresent, review.Uncertain),
            review.Root + " · " + text[review.Recursive ? "Organizer.Recursive" : "Organizer.ScopeFolderOnly"],
            text[review.Complete ? "Organizer.MissingScopeNotice" : "Organizer.MissingIncomplete"]
        };
        foreach (var list in review.Lists)
        {
            lines.Add("");
            lines.Add(text.Get("Organizer.ListLabel", list.Name) + " · " + list.Entries.Count);
            lines.Add(list.Destination);
            if (!string.IsNullOrEmpty(list.Preset.Name)) lines.Add(text["Preset.Title"] + " · " + list.Preset.Name);
            var groups = list.Entries.GroupBy(entry => (entry.Quality, entry.Container, entry.Source.Range)).ToArray();
            foreach (var group in groups.Take(24))
                lines.Add($"{group.Count()} · {text["Quality." + group.Key.Quality]} · {text["Container." + group.Key.Container]} · {group.Key.Range.DisplayText}");
            if (groups.Length > 24) lines.Add(text.Get("Organizer.MoreOptionGroups", groups.Length - 24));
        }
        return string.Join(Environment.NewLine, lines);
    }
}
