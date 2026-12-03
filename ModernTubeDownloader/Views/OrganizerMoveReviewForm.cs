using ModernFormsNext;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class OrganizerMoveReviewForm : Form
{
    internal OrganizerMoveReviewForm(AppServices services, OrganizerBulkReview review)
    {
        var text = services.Localization;
        Text = text["Organizer.Review"];
        Size = new(840, 640);
        MinimumSize = new(560, 440);
        AccessibilityObject.AutomationId = "OrganizerConfirmMove";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        var panel = new Panel { Dock = DockStyle.Fill };
        ExperienceVisual.Surface(panel);
        var facts = new AppThemeTextBox { MultiLine = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            AccessibleAutomationId = "OrganizerMoveReviewFacts" };
        AppUi.Input(facts);
        var reason = review.Exclusions.Select(row => $"{row.Count} · {text[row.Reason]}");
        facts.Text = string.Join(Environment.NewLine, new[]
        {
            text.Get("Organizer.ConfirmMove", review.Ids.Length, review.FileCount, DashboardStyle.Bytes(review.Bytes)),
            "", text["Organizer.Destination"], string.Join(Environment.NewLine, review.Destinations), "",
            text.Get("Organizer.Excluded", review.Exclusions.Sum(row => row.Count), review.Unselected)
        }.Concat(reason));
        var confirm = new DashboardButton { Text = text["Organizer.ConfirmAction"], AccessibleAutomationId = "OrganizerConfirmAction" };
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
}
