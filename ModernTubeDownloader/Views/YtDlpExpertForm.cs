using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class YtDlpExpertForm : Form
{
    private readonly AppServices services;
    private readonly YtDlpExpertService expert;
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly TextBox command = new AppThemeTextBox { Text = "--help", MultiLine = true, ScrollBars = ScrollBars.Both,
        AccessibleAutomationId = "ExpertArguments" };
    private readonly TextBox preview = new AppThemeTextBox { ReadOnly = true, MultiLine = true, ScrollBars = ScrollBars.Both };
    private readonly ExpertConsoleBox stdout = ConsoleBox("ExpertStdout"), stderr = ConsoleBox("ExpertStderr");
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
    private ExpertPagesForm? pages;
    internal Func<ExpertPagesForm, Task>? ShowPages { get; set; }
    internal Func<Form, Task<string?>>? PickPageFolder { get; set; }
    internal Func<Form, Task<string?>>? PickConsoleFile { get; set; }

    internal YtDlpExpertForm(AppServices services, Func<YtDlpExpertService, Task>? showVideoMetadata = null,
        Func<ExpertSkipListForm, Task>? showSkipList = null, Func<Form, Task<string?>>? chooseSkipFile = null,
        Infrastructure.IProcessRunner? skipListRunner = null, Func<Form, Task<string?>>? chooseConfig = null,
        YtDlpExpertService? service = null)
    {
        this.services = services;
        expert = service ?? new(services.Paths, services.Tools, skipListRunner: skipListRunner);
        Text = WindowTitle;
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
        InitializeClients();
        InitializePresentation();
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
        export.AccessibleAutomationId = "ExpertExport";
        cancel.AccessibleAutomationId = "ExpertCancel";
        find.AccessibleAutomationId = "ExpertFind";
        runtime.AccessibleAutomationId = "ExpertRuntime";
        add.AccessibleAutomationId = "ExpertInsert";
        command.TextChanged += (_, _) => { config = null; clientRows.SelectedIndex = -1; Review(); };
        deno.CheckedChanged += (_, _) => Review();
        runtime.SelectedIndexChanged += (_, _) =>
        {
            runtimeRevision++;
            active?.Cancel();
            if (active is not null) facts.Text = T(listing ? "Expert.ClientListNeeded" : "Expert.Cancelled");
            UpdateTitle();
            pages?.InvalidateVersion();
            config = null;
            SetClients(null);
            Review();
        };
        search.TextChanged += (_, _) => Filter();
        catalog.SelectedIndexChanged += (_, _) =>
        {
            var item = catalog.SelectedItem as CatalogItem;
            var help = PresentationHelp(item?.Definition.Name) ??
                (item?.Definition.Name is "--dump-pages" or "--write-pages" ? T("Pages.Scope") :
                item?.Definition.Name == YtDlpClientCatalog.Option ? T("Expert.ClientEffect") :
                item is { Hint.Length: > 0 } ? $"{item.Definition.Name}\n{RestrictionText(item.Definition, "Effect")}" : "");
            catalog.AccessibleName = help.Length == 0 ? T("Expert.Catalog") : help;
            optionHelp.SetToolTip(catalog, help);
        };
        // Moving focus to a button on key-down would deliver Enter's key-up to that button.
        search.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) e.Handled = true; };
        search.KeyUp += (_, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = true; InsertSelected(); } };
        browse.Click += async (_, _) =>
        {
            var picker = new FolderBrowserDialog { Title = T("Expert.Folder"), InitialDirectory = folder };
            if (await picker.ShowDialog(this) != DialogResult.OK || picker.SelectedPath is not { } selected || closed) return;
            folder = selected;
            workingDirectory.Text = selected;
        };
        add.Click += (_, _) => InsertSelected();
        run.Click += async (_, _) => await RunAsync();
        cancel.Click += (_, _) => { active?.Cancel(); UpdateTitle(); };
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
        Closed += (_, _) => StopPresentation();
        surface.Controls.AddRange([explanation, runtime, browse, workingDirectory, import, recheck, forget, deno, search, catalog, add,
            readClients, clientRows, useClient, clearClient, command, preview, run, cancel, export,
            consoleSearch, find, showActivity, direction, paneSize, outputHeading, errorHeading, stdout, stderr, facts, mkv, videoMetadata, cache, cacheMode, skipList]);
        Controls.Add(surface);
        surface.SizeChanged += (_, _) => Arrange();
        Arrange();
        Filter();
        Review();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopPresentation();
            optionHelp.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Filter()
    {
        var term = search.Text.Trim();
        catalog.Items.Clear();
        AddPresentationOptions(term);
        if (term.Length > 0)
        {
            foreach (var flag in new[] { "--load-info-json", "--write-link", "--write-url-link",
                "--write-webloc-link", "--write-desktop-link", "--cache-dir", "--rm-cache-dir" })
            {
                if (YtDlpOptionCatalog.ReviewedLegacy.FindExact(flag) is { } managed &&
                    managed.Spellings.Any(name => name.Contains(term, StringComparison.OrdinalIgnoreCase)))
                    catalog.Items.Add(new CatalogItem(managed, flag is "--cache-dir" or "--rm-cache-dir" ? cache.Text : videoMetadata.Text));
            }
        }
        foreach (var flag in new[] { "--dump-pages", "--write-pages" })
            if (term.Length > 0 && (flag.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                T("Pages.Title").Contains(term, StringComparison.CurrentCultureIgnoreCase)) &&
                YtDlpOptionCatalog.ReviewedLegacy.FindExact(flag) is { } definition)
                catalog.Items.Add(new CatalogItem(definition, T("Pages.Title")));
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
            var hint = option.Name == YtDlpClientCatalog.Option ? T("Expert.ClientHint") :
                YtDlpExpertPolicy.IsRestriction(option) ? RestrictionText(option, "Hint") : "";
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

    private async void InsertSelected()
    {
        if (active is not null || reviewing || catalog.SelectedItem is null) return;
        var name = (catalog.SelectedItem as CatalogItem)?.Definition.Name;
        if (name == TitleFlag) { showActivity.Select(); return; }
        if (name == DirectionFlag) { direction.Select(); return; }
        if (name is "--load-info-json" or "--write-link" or "--write-url-link" or "--write-webloc-link" or "--write-desktop-link")
        {
            videoMetadata.PerformClick();
            return;
        }
        if (name is "--cache-dir" or "--rm-cache-dir") { cache.PerformClick(); return; }
        if (name is "--dump-pages" or "--write-pages")
        {
            if (pages is not null || SelectedVersion is not { } version)
            {
                facts.Text = T("Expert.RuntimeUnavailable");
                return;
            }
            try
            {
                using var dialog = new ExpertPagesForm(expert, services, version, PickPageFolder);
                pages = dialog;
                if (ShowPages is null) await dialog.ShowDialog(this);
                else await ShowPages(dialog);
            }
            catch (Exception) { if (!closed) facts.Text = T("Expert.Failed"); }
            finally { pages = null; }
            return;
        }
        if (name == YtDlpClientCatalog.Option)
        {
            if (clients is null) { facts.Text = T("Expert.ClientListNeeded"); readClients.Select(); }
            else if (clientRows.SelectedItem is YtDlpClientProfile selected) UpdateClient(selected.Value);
            else clientRows.Select();
            return;
        }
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
        var suppressDeno = false;
        reviewedListing = false;
        try
        {
            var plan = config?.Command ?? (configPath is null ? YtDlpExpertService.Prepare(command.Text, SelectedVersion, previewOnly: true, clients: clients) :
                throw new ArgumentException("Expert.ConfigReviewNeeded"));
            plan.VerifyClientEnvironment(services.Settings.Current.ExpertCacheEnabled, deno.Checked);
            reviewedListing = plan.ListsClients;
            var argv = plan.Preview.ToList();
            var enabled = plan.UsesPrivateCache(services.Settings.Current.ExpertCacheEnabled);
            cacheMode.Text = T(enabled ? "ExpertCache.EffectiveOn" : "ExpertCache.EffectiveOff");
            if (enabled)
            {
                var index = argv.IndexOf("--no-cache-dir");
                argv.RemoveAt(index);
                argv.InsertRange(index, ["--cache-dir", "<expert-session>"]);
            }
            suppressDeno = plan.DenoDisabledByCommand;
            if (plan.UsesDeno(deno.Checked)) argv.InsertRange(argv.Count - 2, ["--js-runtimes", "deno:<managed>"]);
            var sources = config is null ? "" : "\n" + string.Join('\n', config.Files.Select(file => $"{file.Name} · SHA-256 {file.Sha256}"));
            var effects = plan.Presets is { } presets ? PresetPresentation.Describe(presets, services.Localization) +
                "\n" + T("Expert.PresetSimulation") + (plan.HasSource ? "" : "\n" + T("Expert.Source")) + "\n" : "";
            var restrictions = string.Concat(plan.Restrictions.Select(item =>
                $"{item.Option.Name} · {item.Origin}\n{RestrictionText(item.Option, "Effect")}\n"));
            var client = plan.Client is null ? "" :
                $"--impersonate {plan.Client} · CLI · yt-dlp {plan.Client.Release.Version}\n{T("Expert.ClientEffect")}\n";
            preview.Text = ExpertConsoleBox.VisibleText(client + restrictions + effects + "--ffmpeg-location <session> " + string.Join(' ', argv) + sources);
            workingDirectory.Text = plan.WritesReport || plan.UsesDeno(deno.Checked) ? T("Expert.PrivateFolder") : folder ?? T("Expert.PrivateFolder");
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
        deno.Enabled &= !suppressDeno;
        deno.AccessibleName = T(suppressDeno ? "Expert.DenoSuppressed" : "Expert.ManagedDeno");
        deno.Text = suppressDeno ? "Deno · --no-js-runtimes" : deno.AccessibleName;
        optionHelp.SetToolTip(deno, deno.AccessibleName);
        add.Enabled &= catalog.Items.Count > 0;
        recheck.Enabled = forget.Enabled = active is null && !reviewing && configPath is not null;
        var idle = active is null && !reviewing;
        runtime.Enabled = idle || listing;
        readClients.Enabled = idle && SelectedVersion is not null;
        clientRows.Enabled = idle && clients is not null;
        useClient.Enabled = clientRows.Enabled && clientRows.SelectedIndex >= 0;
        clearClient.Enabled = idle && (useClient.Enabled || command.Text.Contains(YtDlpClientCatalog.Option, StringComparison.Ordinal));
        if (useClient.Enabled)
        {
            preview.Text = T("Expert.ClientPending") + " · " + clientRows.SelectedItem;
            run.Enabled = false;
        }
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
        if (versions.SequenceEqual(approved)) return;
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
            var text = command.Text;
            var revision = runtimeRevision;
            var receipt = await YtDlpExpertConfiguration.PrepareAsync(path, text, CancellationToken.None, SelectedVersion, clients);
            if (closed || text != command.Text || revision != runtimeRevision || path != configPath) return;
            config = receipt;
            if (!closed) facts.Text = "";
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            if (!closed) facts.Text = T(error.Message.StartsWith("Expert.", StringComparison.Ordinal) ? error.Message : "Expert.ConfigScope");
        }
        finally { reviewing = false; if (!closed) Review(); }
    }

    private async Task RunAsync(bool listOnly = false)
    {
        if (active is not null || reviewing || SelectedVersion is not { } version || !listOnly && !run.Enabled) return;
        var revision = runtimeRevision;
        var reviewed = listOnly ? null : config;
        var text = listOnly ? "--color never " + YtDlpClientCatalog.Listing : command.Text;
        listing = listOnly || reviewedListing;
        using var attempt = new CancellationTokenSource();
        active = attempt;
        UpdateTitle();
        if (listing)
        {
            SetClients(null);
            if (config?.Command.Client is not null) config = null;
        }
        latest = null;
        stdout.Text = stderr.Text = "";
        facts.Text = T("Expert.Running");
        Review();
        try
        {
            var result = reviewed is not null
                ? await expert.RunAsync(reviewed, version, folder, attempt.Token, deno.Checked, services.Settings.Current.ExpertCacheEnabled)
                : await expert.RunAsync(text, version, listOnly ? null : folder, attempt.Token, deno.Checked, services.Settings.Current.ExpertCacheEnabled, clients);
            if (closed) return;
            attempt.Token.ThrowIfCancellationRequested();
            if (revision != runtimeRevision) { facts.Text = T("Expert.ClientListNeeded"); return; }
            latest = result;
            var output = result.Process.StandardOutputText;
            if (result.Report is { } report) output += $"\n\n{YtDlpExpertPolicy.ReportName}\n{report}";
            stdout.Text = ExpertConsoleBox.VisibleText(output);
            stderr.Text = ExpertConsoleBox.VisibleText(result.Process.StandardErrorText);
            facts.Text = string.Format(services.Localization.Culture, T("Expert.Result"), result.Version,
                result.Process.ExitCode, result.Process.Duration.TotalSeconds, result.Files.Count) +
                (result.Process.OutputTruncated ? " · " + T("Expert.Truncated") : "") +
                (result.Files.Count > 0 ? "\n" + ExpertConsoleBox.VisibleText(string.Join(", ", result.Files)) : "");
            if (result.ListsClients)
            {
                SetClients(result.Clients);
                if (clients is null) facts.Text += "\n" + T("Expert.ClientInvalid");
            }
        }
        catch (OperationCanceledException) { if (!closed && revision == runtimeRevision) facts.Text = T("Expert.Cancelled"); }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or
            InvalidDataException or TimeoutException or Infrastructure.ExternalProcessException)
        {
            if (!closed && revision == runtimeRevision)
            {
                if (error is InvalidOperationException && error.Message == "Expert.ConfigChanged") config = null;
                if (error.Message == "Expert.RuntimeUnavailable") { config = null; SetClients(null); }
                facts.Text = T(error.Message.StartsWith("Expert.", StringComparison.Ordinal) ||
                    error.Message.StartsWith("ExpertCache.", StringComparison.Ordinal) ? error.Message :
                    error.Message == "Storage.LowSpace" ? "ExpertCache.LowSpace" : "Expert.Failed");
            }
        }
        finally
        {
            active = null;
            listing = false;
            if (!closed) { UpdateTitle(); Review(); }
        }
    }

    private async Task<string?> PickConsoleFileAsync(Form owner)
    {
        var dialog = new SaveFileDialog { FileName = "yt-dlp-utility.txt", DefaultExtension = "txt", Title = T("Expert.Export") };
        dialog.AddFilter("TXT", "*.txt");
        return await dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }

    private async Task ExportAsync()
    {
        if (latest is not { } result) return;
        var path = await (PickConsoleFile ?? PickConsoleFileAsync)(this);
        if (path is null || closed) return;
        try { await expert.ExportAsync(path, result, CancellationToken.None); }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        { if (!closed) facts.Text = T("Expert.ExportFailed"); }
    }

    private void FindConsole()
    {
        var term = consoleSearch.Text.Trim();
        if (term.Length == 0) return;
        foreach (var pane in new[] { stdout, stderr })
        {
            var index = pane.Text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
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
    private static ExpertConsoleBox ConsoleBox(string id) => new()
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
        var readWidth = Math.Clamp(width / 5, 135, 205);
        var editWidth = Math.Clamp(width / 8, 84, 138);
        readClients.SetBounds(16, 256, readWidth, 32);
        clientRows.SetBounds(24 + readWidth, 256, width - 56 - readWidth - 2 * editWidth, 32);
        useClient.SetBounds(width - 24 - 2 * editWidth, 256, editWidth, 32);
        clearClient.SetBounds(width - 16 - editWidth, 256, editWidth, 32);
        command.SetBounds(16, 297, width - 32, 52);
        var actions = 404 + Math.Clamp((height - 622) / 2, 0, 120);
        preview.SetBounds(16, 358, width - 32, actions - 368);
        run.SetBounds(16, actions, 87, 35);
        cancel.SetBounds(113, actions, 95, 35);
        export.SetBounds(218, actions, 170, 35);
        consoleSearch.SetBounds(398, actions, width - 520, 35);
        find.SetBounds(width - 112, actions, 96, 35);
        showActivity.SetBounds(16, actions + 40, width - 368, 34);
        direction.SetBounds(width - 342, actions + 40, 185, 34);
        paneSize.SetBounds(width - 147, actions + 40, 131, 34);
        outputHeading.SetBounds(16, actions + 78, outputWidth, 24);
        errorHeading.SetBounds(split, actions + 78, errorWidth, 24);
        stdout.SetBounds(16, actions + 104, outputWidth, height - actions - 169);
        stderr.SetBounds(split, actions + 104, errorWidth, height - actions - 169);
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
