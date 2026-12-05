using ModernTubeDownloader.Localization;
using ModernFormsNext;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class StartupUpdateForm : Form
{
    private StartupCoordinator? startup;
    private LocalizationService text;
    private StartupPhase bootstrapPhase;
    private readonly TaskCompletionSource firstPaint = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task FirstPaint => firstPaint.Task;
    private readonly Panel surface = new() { Dock = DockStyle.Fill }, footer = new();
    private readonly AppScrollPanel body = new() { AutoScroll = true };
    private readonly PictureBox logo = new() { Image = AppBranding.Icon, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label title = AppUi.Heading("ModernTubeDownloader", 13);
    private readonly Label version = AppUi.Muted(), status = AppUi.Heading("", 12), detail = AppUi.Muted();
    private readonly DashboardProgress progress = new() { Minimum = 0, Maximum = 100, IsIndeterminate = true };
    private readonly Button installButton = new DashboardButton(), continueButton = new DashboardButton(), skipButton = new DashboardButton();
    private readonly ModernFormsNext.Timer animation = new() { Interval = 40 };
    private StartupUpdateOffer? offer;
    private TaskCompletionSource<StartupUpdateChoice>? decision;
    private bool finished;

    internal StartupUpdateForm(AppServices services, StartupCoordinator startup)
        : this(services.Localization)
    {
        Attach(services.Localization, startup);
    }

    internal StartupUpdateForm(LocalizationService text)
    {
        this.text = text;
        Text = "ModernTubeDownloader";
        Size = new(478, 280);
        MinimumSize = new(410, 265);
        StartPosition = FormStartPosition.CenterScreen;
        UseSystemDecorations = true;
        AccessibilityObject.AutomationId = "StartupUpdateWindow";
        AppBranding.Apply(this);
        ExperienceVisual.Surface(surface);
        ExperienceVisual.Surface(body);
        ExperienceVisual.Surface(footer);
        AppTypography.SetDashboardPresentation(surface, true);
        version.AccessibleAutomationId = "StartupUpdateVersions";
        status.AccessibleAutomationId = "StartupUpdateStatus";
        progress.AccessibleAutomationId = "StartupUpdateProgress";
        title.AutoEllipsis = true;
        version.Multiline = status.Multiline = detail.Multiline = true;
        continueButton.Text = text["Startup.Continue"];
        continueButton.AccessibleAutomationId = "StartupUpdateContinue";
        installButton.AccessibleAutomationId = "StartupUpdateInstallNow";
        skipButton.AccessibleAutomationId = "StartupUpdateSkip";
        ExperienceVisual.Action(installButton, true);
        ExperienceVisual.Action(continueButton, false);
        ExperienceVisual.Action(skipButton, false);
        installButton.Click += (_, _) => Choose(StartupUpdateChoice.UpdateNow);
        continueButton.Click += (_, _) => { if (offer is not null) Choose(StartupUpdateChoice.Later); else ContinueWithoutUpdating(); };
        skipButton.Click += (_, _) => Choose(StartupUpdateChoice.Skip);
        foreach (var button in new[] { installButton, continueButton, skipButton })
            button.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) ContinueWithoutUpdating(); };
        Controls.Add(surface);
        surface.Controls.AddRange([body, footer]);
        body.Controls.AddRange([logo, title, version, status, detail, progress]);
        footer.Controls.AddRange([installButton, continueButton, skipButton]);
        surface.SizeChanged += (_, _) => LayoutContent();
        AppTypography.RegisterLayout(surface, LayoutContent);
        Shown += (_, _) => { if (AppearancePresentation.Current.Global.Animations) animation.Start(); };
        Closing += (_, e) => { if (!finished) { e.Cancel = true; ContinueWithoutUpdating(); } };
        animation.Tick += (_, _) => { if (progress.IsIndeterminate) progress.Invalidate(); };
        AppTypography.CaptureRecipes(surface).Invoke();
        RefreshState();
    }

    internal void Attach(LocalizationService localization, StartupCoordinator coordinator)
    {
        text = localization;
        startup = coordinator;
        continueButton.Text = text["Startup.Continue"];
        coordinator.Changed += OnStartupChanged;
        RefreshState();
    }

    internal void Report(StartupPhase phase)
    {
        if (finished || startup is not null) return;
        bootstrapPhase = phase;
        RefreshState();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        firstPaint.TrySetResult();
    }

    internal async Task<StartupUpdateChoice> ChooseUpdateAsync(StartupUpdateOffer candidate, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (finished) return StartupUpdateChoice.Continue;
        var choice = new TaskCompletionSource<StartupUpdateChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
        offer = candidate;
        decision = choice;
        RefreshState();
        try { return await choice.Task.WaitAsync(token); }
        finally
        {
            offer = null;
            decision = null;
            if (!finished) RefreshState();
        }
    }

    private void Choose(StartupUpdateChoice choice)
    {
        if (offer is null || choice == StartupUpdateChoice.UpdateNow && !installButton.Enabled ||
            decision?.TrySetResult(choice) != true) return;
        installButton.Enabled = continueButton.Enabled = skipButton.Enabled = false;
    }

    private void ContinueWithoutUpdating()
    {
        if (offer is not null) { Choose(StartupUpdateChoice.Continue); return; }
        if (!continueButton.Enabled) return;
        continueButton.Enabled = false;
        startup?.Cancellation.Cancel();
    }

    internal void Finish()
    {
        if (finished) return;
        finished = true;
        animation.Stop();
        Close();
    }

    private void OnStartupChanged(object? sender, EventArgs args) =>
        Application.RunOnUIThread(() => { if (!finished) RefreshState(); });

    private void RefreshState()
    {
        var target = offer?.Version ?? startup?.TargetVersion;
        version.Text = $"{text["Startup.CurrentVersion"]}  {AppBranding.Version}";
        if (target is not null) version.Text += Environment.NewLine + $"{text["Startup.TargetVersion"]}  {target}";
        var phase = offer is not null ? StartupPhase.Available : startup?.Phase ?? bootstrapPhase;
        status.Text = text[phase switch
        {
            StartupPhase.LoadSettings => "Startup.LoadSettings",
            StartupPhase.LoadData => "Startup.LoadData",
            StartupPhase.CreateServices or StartupPhase.ConstructUi => "Startup.Services",
            StartupPhase.Tools => "Provisioning.Title",
            StartupPhase.Check => "Startup.Checking",
            StartupPhase.Available => "Updates.Available",
            StartupPhase.Download => "Startup.Download",
            StartupPhase.Verify => "Startup.Verify",
            StartupPhase.PrepareInstall => "Updates.StartupVerified",
            StartupPhase.Offline => "Startup.Offline",
            StartupPhase.UpdateFailed => "Startup.UpdateFailed",
            StartupPhase.StartServices => "Startup.Services",
            StartupPhase.Ready => "Startup.Ready",
            _ => "Startup.Load"
        }];
        var transfer = phase == StartupPhase.Download ? startup?.Transfer : null;
        progress.Visible = phase != StartupPhase.Ready && offer is null;
        progress.IsIndeterminate = transfer?.Percent is null;
        progress.Value = transfer?.Percent ?? 0;
        if (transfer?.Percent is int percent) status.Text += $"  {percent}%";
        progress.AccessibleName = status.Text;
        var canContinue = startup is not null && phase is StartupPhase.Initialize or StartupPhase.Check or StartupPhase.Download or StartupPhase.Verify or StartupPhase.Available;
        var awaitingDecision = offer is not null && decision?.Task.IsCompleted == false;
        continueButton.Text = offer is null ? text["Startup.Continue"] : text["Updates.Later"];
        installButton.Text = text["Updates.Install"];
        skipButton.Text = text["Updates.Skip"];
        installButton.Visible = skipButton.Visible = offer is not null;
        installButton.Enabled = awaitingDecision && offer?.CanInstall == true;
        skipButton.Enabled = awaitingDecision;
        continueButton.Visible = offer is not null || canContinue;
        continueButton.Enabled = offer is not null ? awaitingDecision : canContinue && startup?.Cancellation.IsCancellationRequested == false;
        detail.Text = transfer is { } bytes
            ? text.Get("Startup.Transfer", FormatBytes(bytes.Bytes), bytes.Total is { } total ? FormatBytes(total) : "—",
                bytes.BytesPerSecond > 0 ? FormatBytes(bytes.BytesPerSecond) : "—")
            : phase switch
            {
                StartupPhase.StartServices when startup?.Outcome is StartupUpdateOutcome.TimedOut or StartupUpdateOutcome.Offline => text["Startup.Offline"],
                StartupPhase.StartServices when startup?.Outcome == StartupUpdateOutcome.Failed => text["Startup.UpdateFailed"],
                _ when offer is { CanInstall: false } => text["Updates.StartupDeferred"],
                _ when offer is not null => "",
                _ => continueButton.Visible ? text["Startup.Detail"] : ""
            };
        LayoutContent();
    }

    private string FormatBytes(long bytes) => (bytes / 1024d / 1024d).ToString("0.0", text.Culture) + " MiB";

    private void LayoutContent()
    {
        const int inset = 20;
        var width = Math.Max(1, surface.ClientSize.Width - 2 * inset);
        var x = inset;
        var y = 10;
        var height = AppTypography.TextHeight(42);
        var hasActions = false;
        foreach (var button in new[] { installButton, continueButton, skipButton })
        {
            if (!button.Visible) continue;
            var buttonWidth = Math.Min(width, DashboardVisual.ActionWidth(button));
            if (x != inset && x + buttonWidth > inset + width) { x = inset; y += height + 6; }
            button.SetBounds(x, y, buttonWidth, height);
            x += buttonWidth + 8;
            hasActions = true;
        }
        var footerHeight = hasActions ? y + height + 12 : 0;
        var bodyHeight = Math.Max(1, surface.ClientSize.Height - footerHeight);
        footer.SetBounds(0, bodyHeight, surface.ClientSize.Width, footerHeight);
        body.SetBounds(0, 0, surface.ClientSize.Width, bodyHeight);

        var origin = body.DisplayRectangle.Location;
        var left = origin.X + inset;
        width = Math.Max(1, width - 16);
        logo.SetBounds(left, origin.Y + 14, 36, 36);
        var headlineWidth = Math.Max(1, width - 46);
        title.SetBounds(left + 46, origin.Y + 13, headlineWidth, DashboardVisual.LabelHeight(title, headlineWidth, 1));
        version.SetBounds(left, Math.Max(logo.Bottom, title.Bottom) + 4, width, DashboardVisual.LabelHeight(version, width, 4));
        status.SetBounds(left, version.Bottom + 10, width, DashboardVisual.LabelHeight(status, width, 5));
        detail.SetBounds(left, status.Bottom + 4, width, DashboardVisual.LabelHeight(detail, width, 6));
        progress.SetBounds(left, detail.Bottom + 8, width, 7);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            finished = true;
            if (startup is not null) startup.Changed -= OnStartupChanged;
            animation.Dispose();
        }
        base.Dispose(disposing);
    }
}
