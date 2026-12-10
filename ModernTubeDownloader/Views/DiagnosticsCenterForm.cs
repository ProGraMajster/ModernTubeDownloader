using System.Globalization;
using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class DiagnosticsCenterForm : Form
{
    private enum Section { Overview, Performance, Logs, Operations, Errors, Environment, Updates, Export, Support }
    private readonly AppServices services;
    private readonly DiagnosticsService diagnostics;
    private readonly FailureEvidence? contextFailure;
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel tabs = new() { WrapContents = true };
    private readonly AppScrollPanel body = new() { AutoScroll = true };
    private readonly Label title = AppUi.Heading("", 17), status = AppUi.Muted();
    private readonly List<(Control Control, int Height, bool Half)> content = [];
    private readonly List<Button> tabButtons = [];
    private readonly ModernFormsNext.Timer timer = new() { Interval = 1000 };
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? query;
    private IDisposable? observation;
    private Section section;
    private bool disposed, busy, layingOut;
    private int elapsedTicks;

    internal DiagnosticsCenterForm(AppServices services, QueueFailureContext queueFailure) :
        this(services, new FailureEvidence(DiagnosticModule.Downloads, DiagnosticStage.Run, queueFailure.Id, queueFailure.CompletedAt,
            queueFailure.Category, queueFailure.MessageKey, queueFailure.HttpStatus,
            Attempt: queueFailure.Attempt, MaximumAttempts: queueFailure.MaximumAttempts)) { }

    internal DiagnosticsCenterForm(AppServices services, FailureEvidence? contextFailure = null)
    {
        this.services = services;
        diagnostics = services.Diagnostics;
        this.contextFailure = contextFailure;
        Text = T("Title");
        Size = new(1120, 890);
        MinimumSize = new(600, 540);
        AccessibilityObject.AutomationId = "DiagnosticsCenterWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        AppUi.BindBackground(tabs);
        AppUi.BindBackground(body);
        status.AccessibleAutomationId = "DiagnosticsCenterStatus";
        foreach (var entry in Enum.GetValues<Section>())
        {
            var button = Button("Tab" + entry, T(entry.ToString()), () => SwitchTo(entry));
            tabs.Controls.Add(button);
            tabButtons.Add(button);
        }
        surface.Controls.AddRange([title, tabs, body, status]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => LayoutPage();
        body.SizeChanged += (_, _) => LayoutPage();
        timer.Tick += (_, _) => UpdateVisible();
        Shown += (_, _) => { timer.Start(); UpdateVisible(); };
        if (contextFailure is not null) filter = new(Operation: contextFailure.Correlation);
        SwitchTo(contextFailure is null ? Section.Overview : Section.Operations);
    }

    private string T(string key) => services.Localization["Diagnostics.Center." + key];
    private string F(string key, params object?[] arguments) => services.Localization.Get("Diagnostics.Center." + key, arguments);
    private CultureInfo Culture => services.Localization.Culture;
    private string FormatNumber(long? value) => value?.ToString("N0", Culture) ?? "—";
    private string Bytes(long? value) => value is { } count ? (count / 1048576d).ToString("N1", Culture) + " MiB" : "—";
    private string Decimal(double? value, string unit) => value is { } number ? number.ToString("N1", Culture) + " " + unit : "—";

    private Button Button(string id, string text, Action click)
    {
        var button = new DashboardButton { Text = text, AccessibleAutomationId = "DiagnosticsCenter" + id };
        AppUi.Secondary(button);
        button.Click += (_, _) => click();
        return button;
    }

    private void SwitchTo(Section next)
    {
        query?.Cancel();
        query = null;
        busy = false;
        observation?.Dispose();
        observation = null;
        section = next;
        elapsedTicks = 0;
        status.Text = "";
        title.Text = T(next.ToString());
        foreach (var (button, index) in tabButtons.Select((button, index) => (button, index)))
        {
            if (index == (int)next) AppUi.Primary(button);
            else AppUi.Secondary(button);
        }
        foreach (var (control, _, _) in content)
        {
            body.Controls.Remove(control);
            control.Dispose();
        }
        content.Clear();
        charts.Clear();
        metrics.Clear();
        selectedOperation = null;
        results = null;
        logRows = null;
        logInspector = null;
        logProperties = null;
        logHeading = activeFilters = null;
        copyEvent = null;
        detail = null;
        openRelated = null;
        lastRows = [];
        logSnapshot = null;
        follow = null;
        fields.Clear();
        previous = this.next = null;
        resources = null;
        operationTimeline = null;
        supportState = null;
        offset = 0;
        switch (next)
        {
            case Section.Overview:
            case Section.Performance:
                observation = diagnostics.Observe();
                BuildPerformance(next == Section.Overview);
                break;
            case Section.Logs: BuildLogs(); break;
            case Section.Operations:
            case Section.Errors:
            case Section.Updates: BuildAnalysis(next); break;
            case Section.Environment: BuildEnvironment(); break;
            case Section.Export: BuildExport(); break;
            case Section.Support: BuildSupport(); break;
        }
        LayoutPage();
        UpdateVisible();
    }

    private void UpdateVisible()
    {
        if (disposed) return;
        if (supportState is not null) supportState.Text = T(diagnostics.SupportActive ? "SupportActive" : "SupportOff");
        if (section is Section.Overview or Section.Performance) RenderPerformance();
        else if (++elapsedTicks % 3 == 0 && section == Section.Logs && follow?.Checked == true &&
            offset == 0 && logRows?.SelectedRowIndex is -1 && logRows.FirstDisplayedScrollingRowIndex <= 0 && !busy &&
            FilterFromFields() == filter)
            _ = LoadLogsAsync(renewAnchor: true, polling: true);
    }

    private void Add(Control control, int height, bool half = false)
    {
        content.Add((control, height, half));
        body.Controls.Add(control);
    }

    private void LayoutPage()
    {
        if (layingOut || disposed || surface.Width < 100) return;
        layingOut = true;
        try
        {
            var width = surface.ClientSize.Width - 32;
            var buttonHeight = AppTypography.TextHeight(32);
            var left = 0;
            var tabRows = 1;
            foreach (var button in tabButtons)
            {
                button.Width = Math.Min(width, Math.Max(82, DashboardVisual.ActionWidth(button)));
                button.Height = buttonHeight;
                button.Margin = new Padding(0, 0, 6, 5);
                if (left > 0 && left + button.Width + 6 > width) { tabRows++; left = 0; }
                left += button.Width + 6;
            }
            title.SetBounds(16, 6, width, AppTypography.TextHeight(35));
            tabs.SetBounds(16, title.Bottom + 3, width, tabRows * (buttonHeight + 5));
            status.SetBounds(16, Math.Max(tabs.Bottom + 36, surface.Height - buttonHeight - 6), width, buttonHeight);
            body.SetBounds(16, tabs.Bottom + 8, width, Math.Max(36, status.Top - tabs.Bottom - 14));
            var offset = body.DisplayRectangle.Location;
            var available = Math.Max(48, body.ClientSize.Width - 20);
            var top = 4;
            for (int i = 0; i < content.Count; i++)
            {
                var (control, height, half) = content[i];
                var pixelHeight = AppTypography.TextHeight(height);
                if (half && available >= 450 && i + 1 < content.Count && content[i + 1].Half)
                {
                    var next = content[++i];
                    var halfWidth = (available - 8) / 2;
                    control.SetBounds(offset.X + 4, offset.Y + top, halfWidth, pixelHeight);
                    next.Control.SetBounds(offset.X + halfWidth + 12, offset.Y + top, halfWidth, AppTypography.TextHeight(next.Height));
                    top += Math.Max(pixelHeight, AppTypography.TextHeight(next.Height)) + 8;
                }
                else
                {
                    control.SetBounds(offset.X + 4, offset.Y + top, available, pixelHeight);
                    top += pixelHeight + 8;
                }
            }
        }
        finally { layingOut = false; }
    }

    private async Task WorkAsync(Func<CancellationToken, Task> work, bool showWorking = true)
    {
        if (disposed) return;
        query?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        query = request;
        busy = true;
        if (showWorking) status.Text = services.Localization["Diagnostics.Working"];
        try
        {
            await work(request.Token);
        }
        catch (OperationCanceledException) { if (query == request && !disposed) status.Text = services.Localization["Status.Cancelled"]; }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            InvalidOperationException or System.Text.Json.JsonException)
        {
            if (query == request && !disposed) status.Text = services.Localization["Diagnostics.Failed"];
        }
        finally
        {
            if (query == request) { query = null; busy = false; }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            lifetime.Cancel();
            lifetime.Dispose();
            observation?.Dispose();
            timer.Dispose();
        }
        base.Dispose(disposing);
    }
}
