using ModernFormsNext;
using System.Diagnostics;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed record PaletteItem(string Name, string Aliases, Action Execute, Func<bool>? Available = null, AppIconKind Icon = AppIconKind.ChevronRight)
{
    internal bool IsAvailable => Available?.Invoke() != false;
}

internal sealed class CommandPaletteForm : Form
{
    private readonly AppServices services;
    private readonly Func<string, IReadOnlyList<PaletteItem>> lookup;
    private readonly Panel content = new() { Dock = DockStyle.Fill };
    private readonly TextBox search = new AppThemeTextBox { AccessibleAutomationId = "CommandPaletteSearch" };
    private readonly ListBox results = new() { AccessibleAutomationId = "CommandPaletteResults" };
    private readonly Label status = AppUi.Muted();
    private readonly AppVectorIcon selectedIcon = new(AppIconKind.ChevronRight, 20, AppThemeTokens.Accent)
        { AccessibilityView = ModernFormsNext.Accessibility.AccessibilityView.Hidden };
    private readonly Button action = new() { AccessibleAutomationId = "CommandPaletteOpen" };
    private readonly Button close = new() { AccessibleAutomationId = "CommandPaletteClose" };
    private IReadOnlyList<PaletteItem> shown = [];
    private readonly Guid operation = Guid.NewGuid();
    private double layoutMs;
    private int layoutPasses;
    private long lastLayoutReport;
    private bool shownOnce;

    internal PaletteItem? Chosen { get; private set; }

    internal CommandPaletteForm(AppServices services, string title,
        Func<string, IReadOnlyList<PaletteItem>> lookup)
    {
        this.services = services;
        this.lookup = lookup;
        var text = services.Localization;
        Text = title;
        UseSystemDecorations = false;
        TitleBar.Visible = false;
        AllowMaximize = false;
        AllowMinimize = false;
        Resizeable = false;
        ClientSize = new(560, 390);
        AccessibilityObject.AutomationId = "CommandPaletteWindow";
        AppWindowLifetime.Attach(this);
        AppUi.BindBackground(content);
        search.Placeholder = title;
        search.AccessibleName = title;
        results.AccessibleName = title;
        action.Text = text["Common.Select"];
        close.Text = text["Common.Close"];
        status.Multiline = true;
        AppUi.Input(search);
        AppUi.Input(results);
        AppUi.Primary(action); AppUi.Secondary(close);
        AppTypography.Bind(results, 11);
        content.Controls.AddRange([search, results, selectedIcon, status, action, close]);
        content.SizeChanged += (_, _) => Arrange();
        Controls.Add(content);
        AppTypography.RegisterLayout(content, Arrange);
        Arrange();
        Shown += (_, _) =>
        {
            shownOnce = true;
            search.Select();
            ReportLayout();
        };
        DpiChanged += (_, _) =>
        {
            if (shownOnce && Stopwatch.GetElapsedTime(lastLayoutReport) >= TimeSpan.FromSeconds(1))
                ReportLayout();
        };
        Closed += (_, _) => services.Logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Controls,
            DiagnosticOutcome.Completed, DiagnosticLevel.Debug, operation));
        search.TextChanged += (_, _) => RefreshResults();
        results.SelectedIndexChanged += (_, _) => PresentSelection();
        action.Click += (_, _) => ChooseCommand();
        close.Click += (_, _) => Close();
        InputBindings.Add(new KeyBinding(new DelegateCommand(() => Move(-1)), new KeyGesture(Keys.Up)));
        InputBindings.Add(new KeyBinding(new DelegateCommand(() => Move(1)), new KeyGesture(Keys.Down)));
        InputBindings.Add(new KeyBinding(new DelegateCommand(ChooseCommand), new KeyGesture(Keys.Enter)));
        InputBindings.Add(new KeyBinding(new DelegateCommand(Close), new KeyGesture(Keys.Escape)));
        RefreshResults();
    }

    internal void CenterOn(Form owner)
    {
        StartPosition = FormStartPosition.Manual;
        // The owner already has its monitor's transform. A newly created dialog
        // can still report the scale of the other monitor before it is shown.
        Location = owner.PointToScreen(new((owner.Size.Width - Size.Width) / 2,
            (owner.Size.Height - Size.Height) / 2));
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        services.Logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Controls, DiagnosticOutcome.Started,
            DiagnosticLevel.Debug, operation));
        Arrange();
    }

    private void ReportLayout()
    {
        lastLayoutReport = Stopwatch.GetTimestamp();
        // The palette places these controls explicitly in the client area.
        // Hidden controls and controls with intentional overflow elsewhere are outside this check.
        var invalid = results.Width <= 1 || results.Height <= results.ItemHeight ||
            results.Right > content.Width || results.Bottom > action.Top || close.Right > content.Width;
        var detailed = services.Logger.IsEnabled(DiagnosticLevel.Debug) ||
            services.Logger is FileAppLogger logger && logger.IsSupportEnabled(DiagnosticModule.Application);
        if (!detailed && !invalid) return;
        var device = content.ClientRectangle.Size;
        var layout = new DiagnosticLayout(DiagnosticLayoutWindow.CommandPalette, content.DeviceDpi,
            new(Size.Width, Size.Height), new(ClientSize.Width, ClientSize.Height), new(device.Width, device.Height),
            layoutPasses, layoutMs,
            [Capture(DiagnosticLayoutPart.Container, content), Capture(DiagnosticLayoutPart.Search, search),
             Capture(DiagnosticLayoutPart.Results, results), Capture(DiagnosticLayoutPart.Status, status),
             Capture(DiagnosticLayoutPart.SelectedIcon, selectedIcon), Capture(DiagnosticLayoutPart.Run, action),
             Capture(DiagnosticLayoutPart.Close, close)]);
        services.Logger.Event(new(DiagnosticModule.Application, DiagnosticStage.Layout,
            invalid ? DiagnosticOutcome.Failed : DiagnosticOutcome.Completed,
            invalid ? DiagnosticLevel.Warn : DiagnosticLevel.Debug, operation)
            { Layout = layout, Reason = invalid ? DiagnosticReason.UI_INITIAL_LAYOUT_INVALID : null });

        static DiagnosticLayoutControl Capture(DiagnosticLayoutPart part, Control control) =>
            new(part, control.Left, control.Top, control.Width, control.Height, control.Visible, (int)control.Dock, (int)control.Anchor);
    }

    private void RefreshResults()
    {
        shown = lookup(search.Text.Trim()).Where(item => item.IsAvailable).Take(20).ToArray();
        results.Items.Clear();
        foreach (var item in shown) results.Items.Add(item.Name);
        results.SelectedIndex = shown.Count > 0 ? 0 : -1;
        PresentSelection();
    }

    private void PresentSelection()
    {
        var index = results.SelectedIndex;
        var item = index >= 0 && index < shown.Count ? shown[index] : null;
        action.Enabled = selectedIcon.Visible = item is not null;
        if (item is not null) selectedIcon.SetKind(item.Icon);
        status.Text = item is null ? services.Localization["CommandPalette.Empty"] : $"{item.Name}  ·  {item.Aliases}";
    }

    private void Move(int direction)
    {
        if (shown.Count == 0) return;
        results.SelectedIndex = Math.Clamp(results.SelectedIndex + direction, 0, shown.Count - 1);
    }

    private void ChooseCommand()
    {
        if (results.SelectedIndex < 0 || results.SelectedIndex >= shown.Count) return;
        var choice = shown[results.SelectedIndex];
        if (!choice.IsAvailable) { RefreshResults(); return; }
        Chosen = choice;
        Close();
    }

    private void Arrange()
    {
        var started = Stopwatch.GetTimestamp();
        var width = Math.Max(1, content.Width - 32);
        var line = AppTypography.TextHeight(36);
        results.ItemHeight = AppTypography.TextHeight(34);
        search.SetBounds(16, 14, width, line);
        var footer = Math.Max(search.Bottom + 3 * line, content.Height - line - 14);
        var resultHeight = Math.Max(1, footer - search.Bottom - line - 16);
        results.SetBounds(16, search.Bottom + 8, width, resultHeight);
        status.SetBounds(46, results.Bottom + 6, Math.Max(1, width - 30), line);
        selectedIcon.SetBounds(18, status.Top + (line - 20) / 2, 20, 20);
        var buttonWidth = Math.Max(1, width / 4);
        action.SetBounds(16, footer, buttonWidth, line);
        close.SetBounds(action.Right + 8, footer, buttonWidth, line);
        layoutPasses++;
        layoutMs += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }
}
