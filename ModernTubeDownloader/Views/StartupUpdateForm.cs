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
    private readonly Panel surface = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly PictureBox logo = new() { Image = AppBranding.Icon, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label title = AppUi.Heading("ModernTubeDownloader", 21);
    private readonly Label version = AppUi.Muted(), status = AppUi.Heading("", 14), detail = AppUi.Muted();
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
        AppTypography.SetDashboardPresentation(surface, true);
        status.AccessibleAutomationId = "StartupUpdateStatus";
        progress.AccessibleAutomationId = "StartupUpdateProgress";
        title.Multiline = version.Multiline = status.Multiline = detail.Multiline = true;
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
        surface.Controls.AddRange([logo, title, version, status, detail, progress, installButton, continueButton, skipButton]);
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
        version.Text = (offer?.Version ?? startup?.TargetVersion) is { } target
            ? text.Get("Updates.Versions", AppBranding.Version, target) : $"v{AppBranding.Version}";
        var phase = startup?.Phase ?? bootstrapPhase;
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
        const int inset = 24;
        var width = Math.Max(1, surface.Width - 2 * inset);
        logo.SetBounds(inset, 20, 44, 44);
        title.SetBounds(inset + 56, 19, Math.Max(1, width - 56), DashboardVisual.LabelHeight(title, Math.Max(1, width - 56), 4));
        version.SetBounds(title.Left, title.Bottom + 1, Math.Max(1, width - 56),
            DashboardVisual.LabelHeight(version, Math.Max(1, width - 56), 3));
        status.SetBounds(inset, Math.Max(logo.Bottom, version.Bottom) + 20, width, DashboardVisual.LabelHeight(status, width, 6));
        detail.SetBounds(inset, status.Bottom + 6, width, DashboardVisual.LabelHeight(detail, width, 6));
        progress.SetBounds(inset, detail.Bottom + 13, width, 7);
        var x = inset;
        var y = (progress.Visible ? progress.Bottom : detail.Bottom) + 17;
        var height = AppTypography.TextHeight(42);
        foreach (var button in new[] { installButton, continueButton, skipButton })
        {
            if (!button.Visible) continue;
            var buttonWidth = Math.Min(width, DashboardVisual.ActionWidth(button));
            if (x != inset && x + buttonWidth > inset + width) { x = inset; y += height + 6; }
            button.SetBounds(x, y, buttonWidth, height);
            x += buttonWidth + 8;
        }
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
