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
    private readonly TextBox command = new AppThemeTextBox { Text = "--help", MultiLine = true, ScrollBars = ScrollBars.Both,
        AccessibleAutomationId = "ExpertArguments" };
    private readonly TextBox preview = new AppThemeTextBox { ReadOnly = true, MultiLine = true, ScrollBars = ScrollBars.Both };
    private readonly TextBox stdout = ConsoleBox("ExpertStdout"), stderr = ConsoleBox("ExpertStderr");
    private readonly TextBox search = new AppThemeTextBox { AccessibleAutomationId = "ExpertOptionSearch" };
    private readonly ToolTip optionHelp = new() { InitialDelay = 350, AutoPopDelay = 15000 };
    private readonly TextBox consoleSearch = new AppThemeTextBox { AccessibleAutomationId = "ExpertConsoleSearch" };
    private readonly ComboBox runtime = new(), catalog = new() { AccessibleAutomationId = "ExpertCatalog" };
    private readonly Label explanation = AppUi.Muted(), workingDirectory = AppUi.Muted(), facts = AppUi.Muted();
    private readonly Label outputHeading = AppUi.Muted("stdout"), errorHeading = AppUi.Muted("stderr");
    private readonly Button browse = new(), add = new(), run = new(), cancel = new(), export = new(), find = new();
    private readonly Button import = new(), recheck = new(), forget = new();
    private readonly Button mkv = new() { AccessibleAutomationId = "ExpertMkvMetadata" };
    private readonly Button videoMetadata = new() { AccessibleAutomationId = "ExpertVideoMetadata" };
    private readonly Button cache = new() { AccessibleAutomationId = "ExpertCacheSettings" };
    private readonly Button skipList = new() { AccessibleAutomationId = "ExpertSkipList" };
    private readonly Label cacheMode = AppUi.Muted();
    private readonly Button paneSize = new() { AccessibleAutomationId = "ExpertConsoleLayout" };
    private readonly CheckBox deno = new() { AccessibleAutomationId = "ExpertManagedDeno" };
    private string[] versions = [];
    private CancellationTokenSource? active;
    private ExpertUtilityResult? latest;
    private string? folder;
    private string? configPath;
    private YtDlpExpertConfiguration? config;
    private bool reviewing;
    private int layoutMode;
    private bool closed;

    internal YtDlpExpertForm(AppServices services, Func<YtDlpExpertService, Task>? showVideoMetadata = null,
        Func<ExpertSkipListForm, Task>? showSkipList = null, Func<Form, Task<string?>>? chooseSkipFile = null,
        Infrastructure.IProcessRunner? skipListRunner = null, Func<Form, Task<string?>>? chooseConfig = null,
        YtDlpExpertService? service = null)
    {
        this.services = services;
        expert = service ?? new(services.Paths, services.Tools, skipListRunner: skipListRunner);
        Text = "yt-dlp Expert CLI";
        AccessibilityObject.AutomationId = "ExpertCliWindow";
        Size = new(1000, 862);
        MinimumSize = new(660, 732);
        StartPosition = FormStartPosition.CenterScreen;
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        foreach (var control in new Control[] { command, preview, stdout, stderr, runtime, catalog, search, consoleSearch }) AppUi.Input(control);
        foreach (var editor in new[] { command, preview, stdout, stderr }) AppTypography.BindMonospace(editor);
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
        SetVersions(YtDlpReviewedReleases.Windows.Where(item => !item.Withdrawn && item.CompatiblePolicies.Contains(YtDlpExpertPolicy.Id))
            .Select(item => item.Version).OrderDescending(StringComparer.Ordinal).ToArray());
        LabelButton(browse, "Expert.Folder");
        LabelButton(add, "Expert.Insert");
        LabelButton(run, "Expert.Run");
        LabelButton(cancel, "Expert.Cancel");
        LabelButton(export, "Expert.Export");
        LabelButton(find, "Expert.Find");
        LabelButton(import, "Expert.ImportConfig");
        LabelButton(recheck, "Expert.ReviewConfig");
        LabelButton(forget, "Expert.ClearConfig");
        LabelButton(paneSize, "Expert.ConsoleLayout");
        LabelButton(mkv, "Mkv.Title");
        LabelButton(videoMetadata, "ExpertVideo.Open");
        LabelButton(cache, "ExpertCache.Title");
        LabelButton(skipList, "SkipList.Title");
        skipList.Click += async (_, _) =>
        {
            if (!skipList.Enabled || SelectedVersion is not { } version) return;
            using var dialog = new ExpertSkipListForm(expert.CreateSkipList(version), version, services.Localization, chooseSkipFile);
            if (showSkipList is null) await dialog.ShowDialog(this);
            else await showSkipList(dialog);
        };
        cacheMode.Multiline = true;
        preview.AccessibleAutomationId = "ExpertPreview";
        facts.AccessibleAutomationId = "ExpertFacts";
        import.AccessibleAutomationId = "ExpertImportConfig";
        recheck.AccessibleAutomationId = "ExpertReviewConfig";
        forget.AccessibleAutomationId = "ExpertClearConfig";
        deno.Text = T("Expert.ManagedDeno");
        deno.AccessibleName = deno.Text;
        AppUi.BindForeground(deno);
        AppUi.BindBackground(deno);
        AppUi.Primary(run);
        run.AccessibleAutomationId = "ExpertRun";
        cancel.AccessibleAutomationId = "ExpertCancel";
        runtime.AccessibleAutomationId = "ExpertRuntime";
        add.AccessibleAutomationId = "ExpertInsert";
        command.TextChanged += (_, _) => { config = null; Review(); };
        deno.CheckedChanged += (_, _) => Review();
        runtime.SelectedIndexChanged += (_, _) => { config = null; Review(); };
        search.TextChanged += (_, _) => Filter();
        catalog.SelectedIndexChanged += (_, _) =>
        {
            var item = catalog.SelectedItem as CatalogItem;
            var help = item is { Hint.Length: > 0 } ? $"{item.Definition.Name}\n{RestrictionText(item.Definition, "Effect")}" : "";
            catalog.AccessibleName = help.Length == 0 ? T("Expert.Catalog") : help;
            optionHelp.SetToolTip(catalog, help);
        };
        search.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = true; InsertSelected(); } };
        browse.Click += async (_, _) =>
        {
            var picker = new FolderBrowserDialog { Title = T("Expert.Folder"), InitialDirectory = folder };
            if (await picker.ShowDialog(this) != DialogResult.OK || picker.SelectedPath is not { } selected || closed) return;
            folder = selected;
            workingDirectory.Text = selected;
        };
        add.Click += (_, _) => InsertSelected();
        run.Click += async (_, _) => await RunAsync();
        cancel.Click += (_, _) => active?.Cancel();
        export.Click += async (_, _) => await ExportAsync();
        find.Click += (_, _) => FindConsole();
        paneSize.Click += (_, _) => { layoutMode = (layoutMode + 1) % 3; Arrange(); };
        mkv.Click += async (_, _) =>
        {
            using var form = new MkvMetadataForm(expert, services.Localization);
            await form.ShowDialog(this);
        };
        videoMetadata.Click += async (_, _) =>
        {
            if (showVideoMetadata is not null) { await showVideoMetadata(expert); return; }
            using var form = new ExpertVideoMetadataForm(expert, services.Localization);
            await form.ShowDialog(this);
        };
        cache.Click += async (_, _) => await OpenCacheAsync();
        import.Click += async (_, _) =>
        {
            string? selected;
            if (chooseConfig is not null) selected = await chooseConfig(this);
            else
            {
                var picker = new OpenFileDialog { Title = T("Expert.ImportConfig") };
                picker.AddFilter("CONF", "*.conf");
                if (await picker.ShowDialog(this) != DialogResult.OK) return;
                selected = picker.FileName;
            }
            if (selected is null || closed) return;
            configPath = selected;
            if (command.Text == "--help") command.Text = "";
            await ReviewConfigAsync();
        };
        recheck.Click += async (_, _) => await ReviewConfigAsync();
        forget.Click += (_, _) => { configPath = null; config = null; Review(); };
        Shown += async (_, _) =>
        {
            try
            {
                var approved = await expert.VersionsAsync(CancellationToken.None);
                if (!closed) SetVersions(approved);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                if (!closed) { SetVersions([]); facts.Text = T("Expert.RuntimeUnavailable"); }
            }
            if (!closed) Review();
        };
        Closed += (_, _) => { closed = true; active?.Cancel(); };
        surface.Controls.AddRange([explanation, runtime, browse, workingDirectory, import, recheck, forget, deno, search, catalog, add, command, preview, run, cancel, export,
            consoleSearch, find, paneSize, outputHeading, errorHeading, stdout, stderr, facts, mkv, videoMetadata, cache, cacheMode, skipList]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        Arrange();
        Filter();
        Review();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) optionHelp.Dispose();
        base.Dispose(disposing);
    }

    private void Filter()
    {
        var term = search.Text.Trim();
        catalog.Items.Clear();
        if (term.Length > 0 && YtDlpOptionCatalog.ReviewedLegacy.FindExact("--force-write-archive") is { } archive &&
            archive.Spellings.Any(name => name.Contains(term, StringComparison.OrdinalIgnoreCase)))
            catalog.Items.Add(new CatalogItem(archive));
        foreach (var name in YtDlpBuiltInPresets.Names)
        {
            var entry = new PresetItem(name);
            if (term.Length > 0 && entry.ToString().Contains(term, StringComparison.OrdinalIgnoreCase)) catalog.Items.Add(entry);
        }
        foreach (var option in YtDlpExpertPolicy.Supported.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            var hint = YtDlpExpertPolicy.IsRestriction(option) ? RestrictionText(option, "Hint") : "";
            if (option.Spellings.Any(name => name.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                !term.StartsWith('-') && hint.Contains(term, StringComparison.CurrentCultureIgnoreCase))
                catalog.Items.Add(new CatalogItem(option, hint));
        }
        if (term.Length == 0)
            foreach (var name in YtDlpBuiltInPresets.Names) catalog.Items.Add(new PresetItem(name));
        if (catalog.Items.Count > 0) catalog.SelectedIndex = 0;
        add.Enabled = active is null && !reviewing && catalog.Items.Count > 0;
    }

    private string RestrictionText(YtDlpOptionDefinition option, string suffix) =>
        T((option.Name == "--no-exec" ? "Expert.NoExec" : "Expert.NoMarkWatched") + suffix);

    private void InsertSelected()
    {
        if (active is not null || reviewing || catalog.SelectedItem is null) return;
        var name = (catalog.SelectedItem as CatalogItem)?.Definition.Name;
        if (name == "--force-write-archive") { skipList.PerformClick(); return; }
        var option = catalog.SelectedItem is PresetItem preset ? "-t " + preset.Name : name + (name switch
        {
            "--print" => " title",
            "--print-to-file" => " title " + YtDlpExpertPolicy.ReportName,
            "--compat-options" => " list-formats --list-formats",
            "--color" => " never",
            _ => ""
        });
        if (command.Text == "--help")
        {
            command.Text = option;
            command.SelectionStart = command.SelectionEnd = option.Length;
        }
        else
        {
            var input = command.Text;
            var start = Math.Clamp(command.SelectionStart, 0, input.Length);
            var end = Math.Clamp(command.SelectionEnd, start, input.Length);
            var before = input[..start];
            var after = input[end..];
            var prefix = before.Length > 0 && !char.IsWhiteSpace(before[^1]) ? " " : "";
            var suffix = after.Length > 0 && !char.IsWhiteSpace(after[0]) ? " " : "";
            command.Text = before + prefix + option + suffix + after;
            command.SelectionStart = command.SelectionEnd = start + prefix.Length + option.Length;
        }
        command.Select();
    }

    private void Review()
    {
        try
        {
            var plan = config?.Command ?? (configPath is null ? YtDlpExpertService.Prepare(command.Text, SelectedVersion, previewOnly: true) :
                throw new ArgumentException("Expert.ConfigReviewNeeded"));
            var argv = plan.Preview.ToList();
            var enabled = plan.UsesPrivateCache(services.Settings.Current.ExpertCacheEnabled);
            cacheMode.Text = T(enabled ? "ExpertCache.EffectiveOn" : "ExpertCache.EffectiveOff");
            if (enabled)
            {
                var index = argv.IndexOf("--no-cache-dir");
                argv.RemoveAt(index);
                argv.InsertRange(index, ["--cache-dir", "<expert-session>"]);
            }
            if (deno.Checked && plan.HasSource) argv.InsertRange(argv.Count - 2, ["--js-runtimes", "deno:<managed>"]);
            var sources = config is null ? "" : "\n" + string.Join('\n', config.Files.Select(file => $"{file.Name} · SHA-256 {file.Sha256}"));
            var effects = plan.Presets is { } presets ? PresetPresentation.Describe(presets, services.Localization) +
                "\n" + T("Expert.PresetSimulation") + (plan.HasSource ? "" : "\n" + T("Expert.Source")) + "\n" : "";
            var restrictions = string.Concat(plan.Restrictions.Select(item =>
                $"{item.Option.Name} · {item.Origin}\n{RestrictionText(item.Option, "Effect")}\n"));
            preview.Text = restrictions + effects + "--ffmpeg-location <session> " + string.Join(' ', argv) + sources;
            workingDirectory.Text = plan.WritesReport || deno.Checked && plan.HasSource ? T("Expert.PrivateFolder") : folder ?? T("Expert.PrivateFolder");
            run.Enabled = active is null && !reviewing && SelectedVersion is not null && (plan.Presets is null || plan.HasSource);
        }
        catch (ArgumentException error)
        {
            cacheMode.Text = "";
            preview.Text = T(error.Message.StartsWith("Expert.", StringComparison.Ordinal) ? error.Message : "Expert.Invalid");
            run.Enabled = false;
        }
        cancel.Enabled = active is not null;
        export.Enabled = active is null && latest is not null;
        browse.Enabled = active is null;
        mkv.Enabled = videoMetadata.Enabled = active is null && !reviewing;
        skipList.Enabled = cache.Enabled = active is null && !reviewing && runtime.SelectedIndex >= 0;
        foreach (var control in new Control[] { command, runtime, import, deno, add }) control.Enabled = active is null && !reviewing;
        add.Enabled &= catalog.Items.Count > 0;
        recheck.Enabled = forget.Enabled = active is null && !reviewing && configPath is not null;
    }

    private async Task OpenCacheAsync()
    {
        if (active is not null || reviewing || runtime.SelectedIndex < 0) return;
        var version = versions[runtime.SelectedIndex];
        reviewing = true;
        Review();
        try
        {
            var scope = await expert.CacheScopeAsync(version, CancellationToken.None);
            if (closed) return;
            using var form = new ExpertCacheForm(expert.Cache, scope, services.Localization, services.Settings.Current.ExpertCacheEnabled);
            await form.ShowDialog(this);
            if (closed || services.Settings.Current.ExpertCacheEnabled == form.CacheEnabled) return;
            services.Settings.Current.ExpertCacheEnabled = form.CacheEnabled;
            await services.Settings.SaveAsync();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or InvalidDataException)
        { if (!closed) facts.Text = T(error.Message.StartsWith("Expert.", StringComparison.Ordinal) ? error.Message : "ExpertCache.Unsafe"); }
        finally { reviewing = false; if (!closed) Review(); }
    }

    private void SetVersions(string[] approved)
    {
        versions = approved;
        runtime.Items.Clear();
        foreach (var version in versions) runtime.Items.Add(version);
        if (versions.Length > 0) runtime.SelectedIndex = 0;
    }

    private async Task ReviewConfigAsync()
    {
        if (configPath is not { } path || active is not null || reviewing) return;
        config = null;
        reviewing = true;
        Review();
        try
        {
            config = await YtDlpExpertConfiguration.PrepareAsync(path, command.Text, CancellationToken.None, SelectedVersion);
            if (!closed) facts.Text = "";
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            if (!closed) facts.Text = T(error.Message.StartsWith("Expert.", StringComparison.Ordinal) ? error.Message : "Expert.ConfigScope");
        }
        finally { reviewing = false; if (!closed) Review(); }
    }

    private async Task RunAsync()
    {
        if (active is not null || reviewing || runtime.SelectedIndex < 0 || configPath is not null && config is null) return;
        using var attempt = new CancellationTokenSource();
        active = attempt;
        latest = null;
        stdout.Text = stderr.Text = "";
        facts.Text = T("Expert.Running");
        Review();
        try
        {
            var result = config is { } reviewed
                ? await expert.RunAsync(reviewed, versions[runtime.SelectedIndex], folder, attempt.Token, deno.Checked, services.Settings.Current.ExpertCacheEnabled)
                : await expert.RunAsync(command.Text, versions[runtime.SelectedIndex], folder, attempt.Token, deno.Checked, services.Settings.Current.ExpertCacheEnabled);
            if (closed) return;
            latest = result;
            stdout.Text = result.Process.StandardOutputText;
            if (result.Report is { } report) stdout.Text += $"\n\n{YtDlpExpertPolicy.ReportName}\n{report}";
            stderr.Text = result.Process.StandardErrorText;
            facts.Text = string.Format(services.Localization.Culture, T("Expert.Result"), result.Version,
                result.Process.ExitCode, result.Process.Duration.TotalSeconds, result.Files.Count) +
                (result.Process.OutputTruncated ? " · " + T("Expert.Truncated") : "") +
                (result.Files.Count > 0 ? "\n" + string.Join(", ", result.Files) : "");
        }
        catch (OperationCanceledException) { if (!closed) facts.Text = T("Expert.Cancelled"); }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or
            InvalidDataException or TimeoutException or Infrastructure.ExternalProcessException)
        {
            if (!closed)
            {
                if (error is InvalidOperationException && error.Message == "Expert.ConfigChanged") config = null;
                facts.Text = T(error.Message.StartsWith("Expert.", StringComparison.Ordinal) ||
                    error.Message.StartsWith("ExpertCache.", StringComparison.Ordinal) ? error.Message :
                    error.Message == "Storage.LowSpace" ? "ExpertCache.LowSpace" : "Expert.Failed");
            }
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
        var height = Math.Max(622, surface.ClientSize.Height);
        var pane = (width - 48) / 2;
        var consoleWidth = width - 46;
        var outputWidth = layoutMode switch { 1 => consoleWidth * 3 / 5, 2 => consoleWidth * 2 / 5, _ => consoleWidth / 2 };
        var errorWidth = consoleWidth - outputWidth;
        var split = 28 + outputWidth;
        explanation.SetBounds(16, 8, width - 32, 35);
        runtime.SetBounds(16, 50, 140, 32);
        browse.SetBounds(166, 50, 150, 32);
        workingDirectory.SetBounds(324, 52, width - 340, 26);
        import.SetBounds(16, 91, 135, 32);
        recheck.SetBounds(159, 91, 104, 32);
        forget.SetBounds(271, 91, 98, 32);
        deno.SetBounds(379, 91, width - 395, 32);
        var third = (width - 52) / 3;
        videoMetadata.SetBounds(16, 132, third, 32);
        mkv.SetBounds(26 + third, 132, third, 32);
        skipList.SetBounds(36 + 2 * third, 132, third, 32);
        cache.SetBounds(16, 173, 238, 32);
        cacheMode.SetBounds(264, 173, width - 280, 38);
        search.SetBounds(16, 214, pane - 92, 32);
        var catalogLeft = pane - 66;
        catalog.SetBounds(catalogLeft, 214, width - 159 - catalogLeft, 32);
        add.SetBounds(width - 147, 214, 131, 32);
        command.SetBounds(16, 256, width - 32, 52);
        var actions = 397 + Math.Clamp((height - 622) / 2, 0, 100);
        preview.SetBounds(16, 317, width - 32, actions - 327);
        run.SetBounds(16, actions, 87, 35);
        cancel.SetBounds(113, actions, 95, 35);
        export.SetBounds(218, actions, 170, 35);
        consoleSearch.SetBounds(398, actions, width - 520, 35);
        find.SetBounds(width - 112, actions, 96, 35);
        paneSize.SetBounds(width - 147, actions + 40, 131, 30);
        outputHeading.SetBounds(16, actions + 44, outputWidth, 24);
        errorHeading.SetBounds(split, actions + 44, Math.Max(36, errorWidth - 131), 24);
        stdout.SetBounds(16, actions + 75, outputWidth, height - actions - 140);
        stderr.SetBounds(split, actions + 75, errorWidth, height - actions - 140);
        facts.SetBounds(16, height - 56, width - 32, 52);
    }

    private string? SelectedVersion => versions.ElementAtOrDefault(runtime.SelectedIndex);

    private sealed record PresetItem(string Name)
    {
        public override string ToString() => $"-t / --preset-alias {Name}";
    }

    private sealed record CatalogItem(YtDlpOptionDefinition Definition, string Hint = "")
    {
        public override string ToString() => string.Join(" / ", Definition.Spellings) + (Hint.Length == 0 ? "" : " · " + Hint);
    }
}
