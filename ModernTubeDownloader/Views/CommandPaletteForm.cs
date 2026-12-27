using ModernFormsNext;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;
using Size = System.Drawing.Size;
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
    private readonly AppScrollPanel content = new() { Dock = DockStyle.Fill };
    private readonly TextBox search = new AppThemeTextBox { AccessibleAutomationId = "CommandPaletteSearch" };
    private readonly ListBox results = new() { AccessibleAutomationId = "CommandPaletteResults" };
    private readonly TextBox status = new AppThemeTextBox
    {
        AccessibleAutomationId = "CommandPaletteSelection", MultiLine = true, ReadOnly = true,
        ScrollBars = ScrollBars.Vertical, TextAlign = ContentAlignment.TopLeft
    };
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
    private bool placing;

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
        ClientSize = PreferredViewport();
        AccessibilityObject.AutomationId = "CommandPaletteWindow";
        AppWindowLifetime.Attach(this);
        AppUi.BindBackground(content);
        search.Placeholder = title;
        search.AccessibleName = title;
        results.AccessibleName = title;
        action.Text = text["Common.Select"];
        close.Text = text["Common.Close"];
        AppUi.Input(search);
        AppUi.Input(results);
        AppUi.Input(status);
        AppUi.Primary(action); AppUi.Secondary(close);
        AppTypography.Bind(results, 11);
        content.Controls.AddRange([search, results, selectedIcon, status, action, close]);
        content.SizeChanged += (_, _) => Arrange();
        Controls.Add(content);
        AppTypography.RegisterLayout(content, () =>
        {
            if (shownOnce) Place(this, center: false);
            Arrange();
        });
        Arrange();
        Shown += (_, _) =>
        {
            shownOnce = true;
            Place(this, center: false);
            search.Select();
            ReportLayout();
        };
        LocationChanged += (_, _) => { if (shownOnce) Place(this, center: false); };
        DpiChanged += (_, _) =>
        {
            if (shownOnce) Place(this, center: false);
            Arrange();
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
        Place(owner, center: true);
    }

    private static Size PreferredViewport() => new(560 + AppTypography.TextHeight(180) - 180,
        390 + AppTypography.TextHeight(220) - 220);

    private void Place(Form anchor, bool center)
    {
        if (placing) return;
        placing = true;
        try
        {
            // Screen coordinates are physical pixels. Use the owner's monitor until our own
            // HWND exists, then use the current one on every DPI or monitor transition.
            var monitor = NativeWorkArea(anchor);
            if (monitor is null && !center) return;
            var frame = new Size(Math.Max(0, Size.Width - ClientSize.Width), Math.Max(0, Size.Height - ClientSize.Height));
            var available = monitor?.ClientLimit(frame) ?? anchor.ClientSize;
            var desired = PreferredViewport();
            var size = new Size(Math.Clamp(available.Width, 1, desired.Width), Math.Clamp(available.Height, 1, desired.Height));
            if (ClientSize != size) ClientSize = size;
            var location = center
                ? anchor.PointToScreen(new((anchor.Size.Width - Size.Width) / 2, (anchor.Size.Height - Size.Height) / 2))
                : Location;
            if (monitor is { } target) location = target.Constrain(location, Size);
            if (Location != location) Location = location;
        }
        finally { placing = false; }
    }

    internal readonly record struct WorkArea(Rectangle Pixels, double Scale)
    {
        internal Size ClientLimit(Size frame) => new(
            Math.Max(1, (int)(Pixels.Width / Scale) - frame.Width),
            Math.Max(1, (int)(Pixels.Height / Scale) - frame.Height));

        internal Point Constrain(Point origin, Size window)
        {
            var right = Pixels.Right - (int)Math.Ceiling(window.Width * Scale);
            var bottom = Pixels.Bottom - (int)Math.Ceiling(window.Height * Scale);
            return new(Math.Clamp(origin.X, Pixels.Left, Math.Max(Pixels.Left, right)),
                Math.Clamp(origin.Y, Pixels.Top, Math.Max(Pixels.Top, bottom)));
        }
    }

    private static WorkArea? NativeWorkArea(Form window)
    {
        if (!OperatingSystem.IsWindows() || window.PlatformHandle.HandleDescriptor != "HWND") return null;
        var handle = window.PlatformHandle.Handle;
        var monitor = MonitorFromWindow(handle, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var dpi = GetDpiForWindow(handle);
        if (monitor == IntPtr.Zero || dpi == 0 || !GetMonitorInfoW(monitor, ref info)) return null;
        return new WorkArea(Rectangle.FromLTRB(info.WorkLeft, info.WorkTop, info.WorkRight, info.WorkBottom), dpi / 96d);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);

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
        status.Text = status.AccessibleName = item is null ? services.Localization["CommandPalette.Empty"] : $"{item.Name}  ·  {item.Aliases}";
        status.SelectionStart = status.SelectionEnd = 0;
        status.ScrollToCaret();
        KeepSelectionVisible();
    }

    private void KeepSelectionVisible()
    {
        var index = results.SelectedIndex;
        if (index < 0 || index >= results.Items.Count) return;
        var count = Math.Max(1, results.VisibleItemCount);
        if (index < results.FirstVisibleIndex) results.FirstVisibleIndex = index;
        else if (index >= results.FirstVisibleIndex + count) results.FirstVisibleIndex = index - count + 1;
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
        // Grow glyph space, not the surrounding padding. Even a forced 560 x 390 viewport
        // retains three complete rows at 200% text. Very short work areas can scroll the panel too.
        var line = Math.Max(36, AppTypography.TextHeight(22) + 10);
        var row = Math.Max(34, AppTypography.TextHeight(21) + 7);
        var description = AppTypography.TextHeight(36);
        const int margin = 14, gap = 5;
        var chrome = 2 * margin + 3 * gap + 2 * line + description;
        var scroll = content.Height < chrome + 2 * row;
        if (content.AutoScroll != scroll) content.AutoScroll = scroll;
        var origin = content.DisplayRectangle.Location;
        var width = Math.Max(1, content.ClientSize.Width - 32 - (scroll ? 20 : 0));
        var left = origin.X + 16;
        search.SetBounds(left, origin.Y + margin, width, line);
        results.ItemHeight = row;
        results.SetBounds(left, search.Bottom + gap, width, Math.Max(2 * row, content.Height - chrome));
        status.SetBounds(left + 30, results.Bottom + gap, Math.Max(1, width - 30), description);
        selectedIcon.SetBounds(left + 2, status.Top + (description - 20) / 2, 20, 20);
        var footer = status.Bottom + gap;
        var buttonWidth = Math.Max(1, (width - 8) / 2);
        action.SetBounds(left, footer, buttonWidth, line);
        close.SetBounds(action.Right + 8, footer, buttonWidth, line);
        KeepSelectionVisible();
        layoutPasses++;
        layoutMs += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }
}
