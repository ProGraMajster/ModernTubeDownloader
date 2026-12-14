using ModernFormsNext;
using ModernFormsNext.WindowKit.Backend.Android;
using SkiaSharp;
using System.Runtime.CompilerServices;

namespace ModernTubeDownloader.Android;

internal sealed partial class AlphaForm : Form
{
    private readonly AlphaApplication application;
    private readonly Panel root = new() { Dock = DockStyle.Fill };
    private readonly Panel header = new(), footer = new();
    private readonly PageHost host = new();
    private readonly PictureBox icon = new() { SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label brand = new() { Text = "ModernTubeDownloader" };
    private readonly Label edition = new() { Text = "Android Alpha  ·  0.1.0-alpha.3" };
    private readonly Button[] tabs = new Button[4];
    private readonly SKBitmap? logo;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ConditionalWeakTable<Control, TextSize> fontSizes = new();
    private float textScale = 1;
    private AlphaTab tab;
    private bool light, polish, details, diagnostics, formatPicker, collectionDiagnostic;
    private string draft = "";

    internal AlphaForm(AlphaApplication application)
    {
        this.application = application;
        (light, polish, tab) = application.State.Load();
        Text = "ModernTubeDownloader";
        AccessibilityObject.AutomationId = "AlphaMainWindow";
        using (var stream = application.Resources?.OpenRawResource(Resource.Drawable.mtd_icon))
            if (stream is not null) logo = SKBitmap.Decode(stream);
        icon.Image = logo;
        MakeTransparent(icon);
        MakeTransparent(brand);
        MakeTransparent(edition);
        MakeTransparent(host);
        root.Style.Border.Width = header.Style.Border.Width = footer.Style.Border.Width = 0;
        header.Controls.AddRange([icon, brand, edition]);
        for (var index = 0; index < tabs.Length; index++)
        {
            var destination = (AlphaTab)index;
            var button = new Button { AccessibleAutomationId = $"Tab{destination}" };
            button.Click += (_, _) => Navigate(destination);
            tabs[index] = button;
            footer.Controls.Add(button);
        }
        root.Controls.AddRange([header, host, footer]);
        Controls.Add(root);
        root.SizeChanged += (_, _) => ArrangeShell();
        Closing += (_, args) =>
        {
            if (formatPicker) { args.Cancel = true; ShowSetup(); }
            else if (collectionDiagnostic) { args.Cancel = true; ShowDiagnostics(); }
            else if (details) { args.Cancel = true; Navigate(AlphaTab.Home); }
            else if (diagnostics) { args.Cancel = true; Navigate(AlphaTab.Settings); }
            else if (tab != AlphaTab.Home) { args.Cancel = true; Navigate(AlphaTab.Home); }
            else if (AndroidWindowKit.Current.ActivityTracker.CurrentActivity is { } activity)
            {
                args.Cancel = true;
                activity.MoveTaskToBack(true);
            }
        };
        application.HostChanged += OnHostChanged;
        application.Runtime.Changed += OnRuntimeChanged;
        application.Queue.Changed += OnRuntimeChanged;
        ApplyTheme();
        Navigate(tab);
    }

    private void OnHostChanged()
    {
        var scale = ReadFontScale();
        if (scale != textScale)
        {
            textScale = scale;
            ResizeText(root);
        }
        ArrangeShell();
        if (diagnostics) RefreshDiagnostics();
        RefreshRuntimeView();
    }

    private void ResizeText(Control control)
    {
        if (fontSizes.TryGetValue(control, out var size)) control.Font = FontFor(size.Points, size.Bold);
        if (control is MobileFlow page) page.SetScale(textScale);
        foreach (var child in control.Controls) ResizeText(child);
    }

    private void Navigate(AlphaTab destination)
    {
        tab = destination;
        details = diagnostics = formatPicker = collectionDiagnostic = false;
        application.State.Save(light, polish, tab);
        Replace(() => destination switch
        {
            AlphaTab.Home => Home(),
            AlphaTab.Downloads => DownloadList(),
            AlphaTab.History => History(),
            _ => Settings()
        });
        ArrangeShell();
    }

    private void Replace(Func<Control> create)
    {
        diagnosticText = null;
        renderRuntime = null;
        queueView = null;
        ReleaseThumbnail();
        var old = host.Page;
        var view = create();
        host.Page = new ContentPage { Content = view };
        ResizeText(view);
        old?.Dispose();
        RefreshRuntimeView();
    }

    private void ApplyTheme()
    {
        ThemeManager.Current.Apply(light ? BuiltInThemes.Light : BuiltInThemes.Dark);
        root.BackColor = Surface;
        header.BackColor = footer.BackColor = Surface;
        brand.ForeColor = Foreground;
        edition.ForeColor = Muted;
    }

    private void ArrangeShell()
    {
        var width = root.ClientSize.Width;
        var height = root.ClientSize.Height;
        var wide = width >= 600 && height < 490;
        var nav = wide ? 120 : 56;
        var headerHeight = 58;
        header.SetBounds(0, 0, width, headerHeight);
        footer.SetBounds(wide ? width - nav : 0, wide ? headerHeight : height - nav, wide ? nav : width, wide ? height - headerHeight : nav);
        host.SetBounds(0, headerHeight, Math.Max(0, width - (wide ? nav : 0)), Math.Max(0, height - headerHeight - (wide ? 0 : nav)));
        icon.SetBounds(14, 9, 38, 38);
        brand.Font = FontFor(15, true);
        brand.SetBounds(61, 4, Math.Max(0, width - 75), 27);
        edition.Font = FontFor(10);
        edition.SetBounds(61, 30, Math.Max(0, width - 75), 19);
        var labels = new[] { L("Home", "Start"), L("Downloads", "Pobrane"), L("History", "Historia"), L("Settings", "Ustawienia") };
        string[] symbols = ["⌂", "↓", "◷", "⚙"];
        for (var index = 0; index < tabs.Length; index++)
        {
            var button = tabs[index];
            button.Text = $"{symbols[index]} {labels[index]}";
            button.AccessibleName = labels[index];
            StyleButton(button, index == (int)tab);
            button.Style.Border.Width = button.StyleHover.Border.Width = button.StylePressed.Border.Width = 0;
            button.Style.Border.Color = button.StyleHover.Border.Color = button.StylePressed.Border.Color = SKColors.Transparent;
            if (index != (int)tab) button.Style.BackgroundColor = Surface;
            var start = index * width / tabs.Length;
            var end = (index + 1) * width / tabs.Length;
            if (wide) button.SetBounds(7, 7 + index * 56, nav - 14, 48);
            else button.SetBounds(start + 2, 4, Math.Max(0, end - start - 4), 46);
        }
    }

    private string L(string english, string translated) => polish ? translated : english;
    private SKColor Surface => new(light ? 0xFFF2F6FBu : 0xFF0D1728u);
    private SKColor Card => new(light ? 0xFFFFFFFFu : 0xFF162438u);
    private SKColor Foreground => new(light ? 0xFF182A44u : 0xFFF2F6FFu);
    private SKColor Muted => new(light ? 0xFF425974u : 0xFFADC4E2u);
    private static readonly SKColor Accent = new(32, 99, 215);
    private SKColor Outline => new(light ? 0xFFD4E0EFu : 0xFF294663u);

    private static float ReadFontScale()
    {
        var scale = AndroidWindowKit.Current.ActivityTracker.CurrentActivity?.Resources?.Configuration?.FontScale ?? 1f;
        return Math.Clamp(scale, 0.8f, 2f);
    }

    private static Font FontFor(float points, bool bold = false) =>
        new("sans-serif", Math.Max(1f, points * ReadFontScale()), bold ? FontStyle.Bold : FontStyle.Regular);

    private T WithFont<T>(T control, int size, bool bold = false) where T : Control
    {
        control.Font = FontFor(size, bold);
        fontSizes.Add(control, new(size, bold));
        return control;
    }

    private Label Caption(string text, int size = 12, bool bold = false, bool muted = false, bool wrap = false)
    {
        var label = WithFont(new Label { Text = text, ForeColor = muted ? Muted : Foreground, Multiline = wrap,
            AccessibleName = text }, size, bold);
        MakeTransparent(label);
        return label;
    }

    private static void MakeTransparent(Control control)
    {
        control.BackColor = SKColors.Transparent;
        foreach (var style in new[] { control.Style, control.StyleHover, control.StyleFocused, control.StyleDisabled })
        {
            style.BackgroundBrush = null;
            style.BackgroundColor = SKColors.Transparent;
            style.Border.Width = 0;
        }
    }

    private static void SetLabel(Label label, string text) => label.AccessibleName = label.Text = text;

    private void StyleEntry(Control control)
    {
        control.BackColor = Card;
        control.ForeColor = Foreground;
        foreach (var style in new[] { control.Style, control.StyleHover, control.StyleFocused })
        {
            style.BackgroundBrush = null;
            style.BackgroundColor = Card;
            style.Border.Color = Outline;
            style.Border.Width = 1;
            style.Border.Radius = 10;
        }
        control.StyleFocused.Border.Color = Accent;
    }

    private Button ActionButton(string text, string id, bool primary = false)
    {
        var button = new Button { Text = text, AccessibleName = text, AccessibleAutomationId = id };
        StyleButton(button, primary);
        return WithFont(button, 11, bold: true);
    }

    private void StyleButton(Button button, bool primary)
    {
        button.Font = FontFor(11, true);
        button.TextAlign = ContentAlignment.MiddleCenter;
        button.BackColor = SKColors.Transparent;
        button.ForeColor = primary ? SKColors.White : Foreground;
        foreach (var style in new[] { button.Style, button.StyleHover, button.StyleFocused, button.StylePressed })
        {
            style.BackgroundBrush = null;
            style.BackgroundColor = primary ? Accent : Card;
            style.Border.Radius = 12;
            style.Border.Color = primary ? SKColors.Transparent : Outline;
            style.Border.Width = primary ? 0 : 1;
        }
        button.StyleFocused.Border.Color = primary ? SKColors.White : Accent;
        button.StyleFocused.Border.Width = 2;
        button.StylePressed.BackgroundColor = primary ? new SKColor(26, 78, 171) : Outline;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            application.HostChanged -= OnHostChanged;
            application.Runtime.Changed -= OnRuntimeChanged;
            application.Queue.Changed -= OnRuntimeChanged;
            renderRuntime = null;
            ReleaseThumbnail();
            languageMenu?.Dispose();
            lifetime.Cancel();
            lifetime.Dispose();
            icon.Image = null;
            logo?.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed record TextSize(int Points, bool Bold);
}
