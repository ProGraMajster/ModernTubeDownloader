using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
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
    private readonly ComboBox shortcuts = new() { AccessibleAutomationId = "CommandPaletteShortcut" };
    private readonly Label status = AppUi.Muted();
    private readonly AppVectorIcon selectedIcon = new(AppIconKind.ChevronRight, 20, AppThemeTokens.Accent)
        { AccessibilityView = ModernFormsNext.Accessibility.AccessibilityView.Hidden };
    private readonly Button action = new() { AccessibleAutomationId = "CommandPaletteOpen" };
    private readonly Button close = new() { AccessibleAutomationId = "CommandPaletteClose" };
    private readonly bool shortcutEditor;
    private IReadOnlyList<PaletteItem> shown = [];
    private bool saving, disposed;

    internal PaletteItem? Chosen { get; private set; }

    internal CommandPaletteForm(AppServices services, string title,
        Func<string, IReadOnlyList<PaletteItem>> lookup, bool shortcutEditor = false)
    {
        this.services = services;
        this.lookup = lookup;
        this.shortcutEditor = shortcutEditor;
        var text = services.Localization;
        Text = title;
        Size = new(680, 500);
        MinimumSize = new(520, 390);
        AccessibilityObject.AutomationId = "CommandPaletteWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(content);
        search.Placeholder = title;
        search.AccessibleName = title;
        shortcuts.AccessibleName = text["CommandPalette.Shortcut"];
        shortcuts.Items.Add("Ctrl+K");
        shortcuts.Items.Add("Ctrl+Shift+K");
        shortcuts.Items.Add(text["Preset.Disabled"]);
        shortcuts.SelectedIndex = Enum.IsDefined(services.Settings.Current.PaletteShortcut)
            ? (int)services.Settings.Current.PaletteShortcut : 0;
        shortcuts.Visible = shortcutEditor;
        shortcuts.Enabled = !services.Settings.LoadFailed;
        action.Text = text["Common.Select"];
        close.Text = text["Common.Close"];
        status.Multiline = true;
        foreach (var control in new Control[] { search, results, shortcuts }) AppUi.Input(control);
        AppUi.Primary(action); AppUi.Secondary(close);
        AppTypography.Bind(results, 11);
        results.ItemHeight = AppTypography.TextHeight(34);
        content.Controls.AddRange([search, results, selectedIcon, status, shortcuts, action, close]);
        Controls.Add(content);
        content.SizeChanged += (_, _) => Arrange();
        Shown += (_, _) => search.Select();
        search.TextChanged += (_, _) => RefreshResults();
        shortcuts.SelectedIndexChanged += async (_, _) => await SaveShortcutAsync();
        results.SelectedIndexChanged += (_, _) => PresentSelection();
        action.Click += (_, _) => ChooseCommand();
        close.Click += (_, _) => Close();
        InputBindings.Add(new KeyBinding(new DelegateCommand(() => Move(-1), () => !shortcuts.Focused), new KeyGesture(Keys.Up)));
        InputBindings.Add(new KeyBinding(new DelegateCommand(() => Move(1), () => !shortcuts.Focused), new KeyGesture(Keys.Down)));
        InputBindings.Add(new KeyBinding(new DelegateCommand(ChooseCommand, () => !shortcuts.Focused), new KeyGesture(Keys.Enter)));
        InputBindings.Add(new KeyBinding(new DelegateCommand(Close), new KeyGesture(Keys.Escape)));
        RefreshResults();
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
        if (shown.Count == 0 || shortcuts.Focused) return;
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

    private async Task SaveShortcutAsync()
    {
        if (saving || disposed || services.Settings.LoadFailed || shortcuts.SelectedIndex < 0) return;
        saving = true;
        shortcuts.Enabled = false;
        var old = services.Settings.Current.PaletteShortcut;
        try
        {
            services.Settings.Current.PaletteShortcut = (CommandPaletteShortcut)shortcuts.SelectedIndex;
            await services.Settings.SaveAsync();
        }
        catch (Exception error)
        {
            services.Settings.Current.PaletteShortcut = old;
            if (!disposed)
            {
                shortcuts.SelectedIndex = Enum.IsDefined(old) ? (int)old : 0;
                status.Text = services.Localization["Queue.Batch.Failed"];
            }
            services.Logger.Error("Could not save the command palette shortcut.", error);
        }
        finally { saving = false; if (!disposed) shortcuts.Enabled = true; }
    }

    private void Arrange()
    {
        var width = Math.Max(1, content.Width - 32);
        var line = AppTypography.TextHeight(36);
        search.SetBounds(16, 14, width, line);
        var footer = Math.Max(search.Bottom + 3 * line, content.Height - line - 14);
        var resultHeight = Math.Max(1, footer - search.Bottom - line - 16);
        results.SetBounds(16, search.Bottom + 8, width, resultHeight);
        status.SetBounds(46, results.Bottom + 6, Math.Max(1, width - 30), line);
        selectedIcon.SetBounds(18, status.Top + (line - 20) / 2, 20, 20);
        var buttonWidth = Math.Max(1, width / 4);
        action.SetBounds(16, footer, buttonWidth, line);
        close.SetBounds(action.Right + 8, footer, buttonWidth, line);
        if (shortcutEditor)
            shortcuts.SetBounds(close.Right + 8, footer, Math.Max(1, width - 2 * buttonWidth - 16), line);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) disposed = true;
        base.Dispose(disposing);
    }
}
