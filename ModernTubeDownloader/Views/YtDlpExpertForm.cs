using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class YtDlpExpertForm : Form
{
    private readonly AppServices services;
    private readonly YtDlpExpertService expert;
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly TextBox command = new AppThemeTextBox { Text = "--help", MultiLine = true, AccessibleAutomationId = "ExpertArguments" };
    private readonly TextBox preview = new AppThemeTextBox { ReadOnly = true, MultiLine = true, ScrollBars = ScrollBars.Vertical };
    private readonly TextBox stdout = ConsoleBox("ExpertStdout"), stderr = ConsoleBox("ExpertStderr");
    private readonly TextBox search = new AppThemeTextBox { AccessibleAutomationId = "ExpertOptionSearch" };
    private readonly TextBox consoleSearch = new AppThemeTextBox { AccessibleAutomationId = "ExpertConsoleSearch" };
    private readonly ComboBox runtime = new(), catalog = new() { AccessibleAutomationId = "ExpertCatalog" };
    private readonly Label explanation = AppUi.Muted(), workingDirectory = AppUi.Muted(), facts = AppUi.Muted();
    private readonly Label outputHeading = AppUi.Muted("stdout"), errorHeading = AppUi.Muted("stderr");
    private readonly Button browse = new(), add = new(), run = new(), cancel = new(), export = new(), find = new();
    private readonly string[] versions = YtDlpReviewedReleases.Windows.Where(item => !item.Withdrawn && item.CompatiblePolicies.Contains(YtDlpExpertPolicy.Id))
        .Select(item => item.Version).Reverse().ToArray();
    private CancellationTokenSource? active;
    private ExpertUtilityResult? latest;
    private string? folder;
    private bool closed;

    internal YtDlpExpertForm(AppServices services)
    {
        this.services = services;
        expert = new(services.Paths, services.Tools);
        Text = "yt-dlp Expert CLI";
        AccessibilityObject.AutomationId = "ExpertCliWindow";
        Size = new(1000, 780);
        MinimumSize = new(640, 590);
        StartPosition = FormStartPosition.CenterScreen;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        foreach (var control in new Control[] { command, preview, stdout, stderr, runtime, catalog, search, consoleSearch }) AppUi.Input(control);
        explanation.Text = T("Expert.Description");
        explanation.Multiline = true;
        facts.Multiline = true;
        workingDirectory.Text = T("Expert.PrivateFolder");
        runtime.AccessibleName = T("Expert.Runtime");
        catalog.AccessibleName = T("Expert.Catalog");
        preview.AccessibleName = T("Expert.Preview");
        command.AccessibleName = T("Expert.Arguments");
        search.Placeholder = T("Expert.FindOption");
        consoleSearch.Placeholder = T("Expert.FindConsole");
        foreach (var version in versions) runtime.Items.Add(version);
        if (versions.Length > 0) runtime.SelectedIndex = 0;
        LabelButton(browse, "Expert.Folder");
        LabelButton(add, "Expert.Insert");
        LabelButton(run, "Expert.Run");
        LabelButton(cancel, "Expert.Cancel");
        LabelButton(export, "Expert.Export");
        LabelButton(find, "Expert.Find");
        AppUi.Primary(run);
        run.AccessibleAutomationId = "ExpertRun";
        add.AccessibleAutomationId = "ExpertInsert";
        command.TextChanged += (_, _) => Review();
        search.TextChanged += (_, _) => Filter();
        browse.Click += async (_, _) =>
        {
            var picker = new FolderBrowserDialog { Title = T("Expert.Folder"), InitialDirectory = folder };
            if (await picker.ShowDialog(this) != DialogResult.OK || picker.SelectedPath is not { } selected || closed) return;
            folder = selected;
            workingDirectory.Text = selected;
        };
        add.Click += (_, _) =>
        {
            if (catalog.SelectedItem is not CatalogItem item) return;
            command.Text = item.Definition.Name + (item.Definition.Name == "--print" ? " title" : item.Definition.Name == "--color" ? " never" : "");
            command.Select();
        };
        run.Click += async (_, _) => await RunAsync();
        cancel.Click += (_, _) => active?.Cancel();
        export.Click += async (_, _) => await ExportAsync();
        find.Click += (_, _) => FindConsole();
        Closed += (_, _) => { closed = true; active?.Cancel(); };
        surface.Controls.AddRange([explanation, runtime, browse, workingDirectory, search, catalog, add, command, preview, run, cancel, export,
            consoleSearch, find, outputHeading, errorHeading, stdout, stderr, facts]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        Arrange();
        Filter();
        Review();
    }

    private void Filter()
    {
        var term = search.Text.Trim();
        catalog.Items.Clear();
        foreach (var option in YtDlpExpertPolicy.Supported.Where(definition =>
                     definition.Spellings.Any(spelling => spelling.Contains(term, StringComparison.OrdinalIgnoreCase)))
                     .OrderBy(item => item.Name, StringComparer.Ordinal))
            catalog.Items.Add(new CatalogItem(option));
        if (catalog.Items.Count > 0) catalog.SelectedIndex = 0;
        add.Enabled = catalog.Items.Count > 0;
    }

    private void Review()
    {
        try
        {
            preview.Text = "--ffmpeg-location <session> " + string.Join(' ', YtDlpExpertService.Prepare(command.Text).Preview);
            run.Enabled = active is null && versions.Length > 0;
        }
        catch (ArgumentException error)
        {
            preview.Text = T(error.Message.StartsWith("Expert.", StringComparison.Ordinal) ? error.Message : "Expert.Invalid");
            run.Enabled = false;
        }
        cancel.Enabled = active is not null;
        export.Enabled = active is null && latest is not null;
        browse.Enabled = active is null;
    }

    private async Task RunAsync()
    {
        if (active is not null || runtime.SelectedIndex < 0) return;
        using var attempt = new CancellationTokenSource();
        active = attempt;
        latest = null;
        stdout.Text = stderr.Text = "";
        facts.Text = T("Expert.Running");
        Review();
        try
        {
            var result = await expert.RunAsync(command.Text, versions[runtime.SelectedIndex], folder, attempt.Token);
            if (closed) return;
            latest = result;
            stdout.Text = result.Process.StandardOutputText;
            stderr.Text = result.Process.StandardErrorText;
            facts.Text = string.Format(services.Localization.Culture, T("Expert.Result"), result.Version,
                result.Process.ExitCode, result.Process.Duration.TotalSeconds, result.Files.Count) +
                (result.Process.OutputTruncated ? " · " + T("Expert.Truncated") : "") +
                (result.Files.Count > 0 ? "\n" + string.Join(", ", result.Files) : "");
        }
        catch (OperationCanceledException) { if (!closed) facts.Text = T("Expert.Cancelled"); }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or Infrastructure.ExternalProcessException)
        {
            if (!closed) facts.Text = T(error.Message.StartsWith("Expert.", StringComparison.Ordinal) ? error.Message : "Expert.Failed");
        }
        finally { active = null; if (!closed) Review(); }
    }

    private async Task ExportAsync()
    {
        if (latest is not { } result) return;
        var dialog = new SaveFileDialog { FileName = "yt-dlp-utility.txt", DefaultExtension = "txt", Title = T("Expert.Export") };
        dialog.AddFilter("TXT", "*.txt");
        if (await dialog.ShowDialog(this) != DialogResult.OK || dialog.FileName is not { } path || closed) return;
        try { await expert.ExportAsync(path, result, CancellationToken.None); }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
        { if (!closed) facts.Text = T("Expert.ExportFailed"); }
    }

    private void FindConsole()
    {
        var term = consoleSearch.Text.Trim();
        if (term.Length == 0) return;
        foreach (var pane in new[] { stdout, stderr })
        {
            var index = pane.Text.IndexOf(term, StringComparison.CurrentCultureIgnoreCase);
            if (index < 0) continue;
            pane.Select();
            pane.SelectionStart = index;
            pane.SelectionEnd = index + term.Length;
            pane.ScrollToCaret();
            return;
        }
        facts.Text = T("Expert.NoMatch");
    }

    private string T(string key) => services.Localization[key];
    private static TextBox ConsoleBox(string id) => new AppThemeTextBox
        { MultiLine = true, ReadOnly = true, ScrollBars = ScrollBars.Both, AccessibleAutomationId = id };

    private void LabelButton(Button button, string key) { button.Text = T(key); AppUi.Secondary(button); }

    private void Arrange()
    {
        var width = Math.Max(620, surface.ClientSize.Width);
        var height = Math.Max(540, surface.ClientSize.Height);
        var pane = (width - 48) / 2;
        explanation.SetBounds(16, 8, width - 32, 35);
        runtime.SetBounds(16, 50, 140, 32);
        browse.SetBounds(166, 50, 150, 32);
        workingDirectory.SetBounds(324, 52, width - 340, 26);
        search.SetBounds(16, 91, pane - 92, 32);
        var catalogLeft = pane - 66;
        catalog.SetBounds(catalogLeft, 91, width - 159 - catalogLeft, 32);
        add.SetBounds(width - 147, 91, 131, 32);
        command.SetBounds(16, 133, width - 32, 52);
        preview.SetBounds(16, 194, width - 32, 70);
        run.SetBounds(16, 274, 87, 35);
        cancel.SetBounds(113, 274, 95, 35);
        export.SetBounds(218, 274, 170, 35);
        consoleSearch.SetBounds(398, 274, width - 520, 35);
        find.SetBounds(width - 112, 274, 96, 35);
        outputHeading.SetBounds(16, 317, pane, 24);
        errorHeading.SetBounds(28 + pane, 317, pane, 24);
        stdout.SetBounds(16, 345, pane, height - 410);
        stderr.SetBounds(28 + pane, 345, pane, height - 410);
        facts.SetBounds(16, height - 56, width - 32, 52);
    }

    private sealed record CatalogItem(YtDlpOptionDefinition Definition)
    {
        public override string ToString() => string.Join(" / ", Definition.Spellings);
    }
}
