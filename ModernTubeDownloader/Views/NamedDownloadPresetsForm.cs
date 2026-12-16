using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class NamedDownloadPresetsForm : Form
{
    private readonly AppServices services;
    private readonly Panel surface = new() { Dock = DockStyle.Fill };
    private readonly AppScrollFlowLayoutPanel body = new()
    {
        Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new(12)
    };
    private readonly ComboBox saved = new() { AccessibleAutomationId = "NamedPresetList" };
    private readonly TextBox name = new AppThemeTextBox() { AccessibleAutomationId = "NamedPresetName" };
    private readonly TextBox directory = new AppThemeTextBox() { AccessibleAutomationId = "NamedPresetDirectory" };
    private readonly ComboBox quality = new(), container = new();
    private readonly ComboBox[] flags = [new(), new(), new(), new()];
    private readonly Button create = new(), duplicate = new(), remove = new(), save = new(), use = new(), close = new();
    private readonly Button enhancements = new(), resetEnhancements = new(), preview = new();
    private readonly Button import = new(), export = new();
    private readonly Label status = AppUi.Muted(), enhancementState = AppUi.Muted();
    private readonly PreferredVideoContainer[] containers = Enum.GetValues<PreferredVideoContainer>();
    private readonly CancellationTokenSource lifetime = new();
    private IReadOnlyList<DownloadPreset> list = [];
    private Guid? editingId;
    private SubtitleOptions? editedSubtitles;
    private SponsorBlockOptions? editedSponsor;
    private YtDlpMediaIntent? editedMedia;
    private bool loading, working, disposed;

    internal DownloadPreset? SelectedPreset { get; private set; }

    internal NamedDownloadPresetsForm(AppServices services, bool canUse)
    {
        this.services = services;
        Text = T("Preset.Title");
        Size = new(730, 780);
        MinimumSize = new(510, 420);
        AccessibilityObject.AutomationId = "NamedPresetsWindow";
        AppBranding.Apply(this);
        ExperienceVisual.ApplyWindow(this);
        AppUi.BindBackground(surface);
        AppUi.BindBackground(body);
        Controls.Add(surface);
        surface.Controls.Add(body);
        AddInput(saved, T("Preset.Title"));
        AddButtons((create, "Preset.New"), (duplicate, "Preset.Duplicate"), (remove, "Preset.Remove"), (preview, "Preset.EffectivePreview"));
        AddButtons((import, "Preset.Import"), (export, "Preset.Export"));
        AddInput(name, T("Preset.Name"));
        Add(AppUi.Heading(T("Downloads.Quality") + " / " + T("Downloads.Container"), 12), 28);
        AddInput(quality, T("Downloads.Quality"));
        AddInput(container, T("Downloads.Container"));
        AddInput(directory, T("Preset.Destination"), section: true);
        name.Placeholder = T("Preset.Name");
        directory.Placeholder = T("Preset.Inherit");
        quality.Items.Add(T("Preset.Inherit"));
        foreach (var value in QualityPreset.All) quality.Items.Add(T($"Quality.{value.Id}"));
        container.Items.Add(T("Preset.Inherit"));
        foreach (var value in containers) container.Items.Add(T($"Container.{value}"));
        Add(AppUi.Heading(T("Settings.Behavior"), 12), 28);
        foreach (var (picker, key) in flags.Zip(new[]
                 { "Settings.MetadataJson", "Settings.SaveMetadataSidecar", "Settings.SetFileCreationTime", "Settings.Thumbnails" }))
        {
            AddInput(picker, T(key));
            picker.Items.Add(T("Preset.Inherit"));
            picker.Items.Add(T("Preset.Enabled"));
            picker.Items.Add(T("Preset.Disabled"));
        }
        Add(AppUi.Heading(T("Advanced.Title"), 12), 28);
        AddButtons((enhancements, "Advanced.Title"), (resetEnhancements, "Advanced.UseDefaults"));
        Add(enhancementState, 36);
        AddFooter();
        use.Visible = canUse;
        AppUi.Primary(canUse ? use : save);
        body.SizeChanged += (_, _) => ResizeRows();
        saved.SelectedIndexChanged += (_, _) => { if (!loading) Edit(saved.SelectedIndex >= 0 ? list[saved.SelectedIndex] : null); };
        create.Click += (_, _) => Edit(null);
        duplicate.Click += (_, _) =>
        {
            if (Current is not { } entry) return;
            Edit(entry);
            editingId = null;
            loading = true;
            saved.SelectedIndex = -1;
            loading = false;
            name.Text = "";
            RefreshButtons();
        };
        save.Click += async (_, _) => await RunAsync(async () =>
        {
            var value = await services.DownloadPresets.SaveAsync(editingId, name.Text, ReadOptions(), lifetime.Token);
            if (!disposed) await ReloadAsync(value.Id);
        });
        remove.Click += async (_, _) =>
        {
            if (Current is not { } entry) return;
            using var confirm = AppMessageBox.Confirmation(T("Preset.Remove"), entry.Name, T("Preset.Remove"), T("Common.Cancel"), "NamedPresetRemove");
            if (await confirm.ShowDialog(this) != DialogResult.Yes || disposed) return;
            await RunAsync(async () =>
            {
                await services.DownloadPresets.RemoveAsync(entry.Id, lifetime.Token);
                if (!disposed) await ReloadAsync();
            });
        };
        enhancements.Click += async (_, _) =>
        {
            using var form = new AdvancedDownloadOptionsForm(services.Localization, services.Settings.Current, null,
                editedSubtitles ?? services.Settings.Current.SubtitleDefaults,
                editedSponsor ?? services.Settings.Current.SponsorBlockDefaults,
                SelectedContainer() ?? services.Settings.Current.PreferredVideoContainer, editedMedia, services.Archives);
            if (await form.ShowDialog(this) != DialogResult.OK || disposed) return;
            editedSubtitles = form.Subtitles;
            editedSubtitles.AdditionalData = null;
            editedSponsor = form.SponsorBlock;
            editedSponsor.AdditionalData = null;
            editedMedia = form.Media;
            RefreshButtons();
        };
        resetEnhancements.Click += (_, _) => { editedSubtitles = null; editedSponsor = null; editedMedia = null; RefreshButtons(); };
        preview.Click += async (_, _) => await PreviewAsync();
        import.Click += async (_, _) => await RunAsync(async () =>
        {
            var picker = new OpenFileDialog();
            picker.AddFilter("JSON", "*.json");
            if (await picker.ShowDialog(this) != DialogResult.OK || picker.FileName is not { } path) return;
            var draft = await DownloadPresetLibrary.ReadPortableAsync(path, lifetime.Token);
            if (disposed) return;
            Edit(draft);
            editingId = null;
            RefreshButtons();
        });
        export.Click += async (_, _) => await RunAsync(async () =>
        {
            var picker = new SaveFileDialog { DefaultExtension = "json", FileName = "mtd-preset.json" };
            picker.AddFilter("JSON", "*.json");
            if (await picker.ShowDialog(this) != DialogResult.OK || picker.FileName is not { } path) return;
            await DownloadPresetLibrary.WritePortableAsync(path,
                new DownloadPreset(Guid.Empty, string.IsNullOrWhiteSpace(name.Text) ? T("Preset.Name") : name.Text.Trim(), 1, ReadOptions()), lifetime.Token);
        });
        use.Click += (_, _) => { SelectedPreset = Current; Close(); };
        close.Click += (_, _) => Close();
        Shown += async (_, _) => await RunAsync(() => ReloadAsync());
        Edit(null);
    }

    private string T(string key) => services.Localization[key];
    private DownloadPreset? Current => editingId is { } id ? list.FirstOrDefault(entry => entry.Id == id) : null;

    internal static string Describe(AppServices services, EffectiveDownloadPreset preset, bool includeDirectory = true)
    {
        var text = services.Localization;
        var subtitles = preset.Subtitles;
        var sponsor = preset.SponsorBlock;
        string Flag(bool value) => text[value ? "Preset.Enabled" : "Preset.Disabled"];
        var lines = new List<string>
        {
            preset.Name,
            $"{text[$"Quality.{preset.Quality.Id}"]} · {text[$"Container.{preset.Container}"]}",
            $"{text["Settings.Subtitles"]} · {Flag(subtitles.Enabled)}",
            $"SponsorBlock · {Flag(sponsor.Mode != SponsorBlockMode.Off)}",
            $"{text["Settings.Thumbnails"]} · {Flag(preset.Output.IncludeThumbnail)}",
            $"{text["Settings.MetadataJson"]} · {Flag(preset.Output.StoreMetadata)}",
            $"{text["Settings.SaveMetadataSidecar"]} · {Flag(preset.Output.WriteSidecar)}",
            $"{text["Settings.SetFileCreationTime"]} · {Flag(preset.Output.UsePublishDate)}"
        };
        if (includeDirectory) lines.Insert(2, preset.Directory);
        if (subtitles.Enabled) lines[includeDirectory ? 3 : 2] += " · " + string.Join(", ", subtitles.Languages);
        if (sponsor.Mode != SponsorBlockMode.Off)
            lines[includeDirectory ? 4 : 3] += $" · {text[$"SponsorBlockMode.{sponsor.Mode}"]} · {string.Join(", ", sponsor.Categories)}";
        if (preset.Media is { } media)
        {
            lines.Add($"{text["MediaOptions.Title"]} · {text[$"MediaOptions.Mode.{media.Mode}"]}" +
                (media.Audio is { } audio ? $" · {YtDlpMediaPolicy.Name(audio)}" : ""));
            if (media.Output?.PlaylistMetafiles is { } playlistFiles)
                lines.Add($"{text["OutputOptions.PlaylistMetafiles"]} · {Flag(playlistFiles)}");
            if (media.Output?.Comments is { } comments)
            {
                lines.Add($"{text["Comments.Write"]} · {Flag(comments)}");
                if (comments) lines.Add(text.Get("Comments.Preview",
                    YtDlpOutputPolicy.Render(media.Output, new Dictionary<string, string?>(), "json"),
                    LocalVideoComments.MaximumComments, LocalVideoComments.MaximumBytes / (1024 * 1024)));
            }
            if (media.Workflow?.Selection?.BreakPerInput is { } perInput)
                lines.Add(text[perInput ? "Selection.StopThisInput" : "Selection.StopGroup"]);
        }
        return string.Join(Environment.NewLine, lines);
    }

    internal static async Task<bool> ConfirmAsync(AppServices services, Form owner, EffectiveDownloadPreset preset,
        IReadOnlyList<string>? taskOverrides = null)
    {
        var text = services.Localization;
        var body = Describe(services, preset);
        if (taskOverrides is { Count: > 0 })
            body = text["Preset.TaskOverrides"] + " · " + string.Join(" · ", taskOverrides) + Environment.NewLine + Environment.NewLine + body;
        using var confirm = AppMessageBox.Confirmation(text["Preset.Title"], body,
            text["Preset.Use"], text["Common.Cancel"], "NamedPresetConfirm");
        confirm.Size = new(Math.Max(620, confirm.Size.Width), AppTypography.TextHeight(430));
        return await confirm.ShowDialog(owner) == DialogResult.Yes;
    }

    private void AddInput(Control control, string label, bool section = false)
    {
        var heading = section ? AppUi.Heading(label, 12) : AppUi.Muted(label);
        heading.AutoEllipsis = true;
        Add(heading, section ? 28 : 22);
        control.AccessibleName = label;
        AppUi.Input(control);
        Add(control, 32);
    }

    private void AddButtons(params (Button Button, string Key)[] buttons)
    {
        var group = new FlowLayoutPanel { WrapContents = true };
        AppUi.BindBackground(group);
        StyleButtons(group, buttons);
        void SizeGroup()
        {
            var isWrapped = buttons.Sum(pair => pair.Button.Width + pair.Button.Margin.Horizontal) > group.Width;
            group.Height = AppTypography.TextHeight(isWrapped ? 84 : 46);
        }
        group.SizeChanged += (_, _) => SizeGroup();
        Add(group, 46);
    }

    private void AddFooter()
    {
        var footer = new Panel { Dock = DockStyle.Bottom, Height = AppTypography.TextHeight(86) };
        var actions = new FlowLayoutPanel { WrapContents = false, Dock = DockStyle.Fill, Padding = new(12, 0, 12, 0) };
        status.Multiline = true;
        status.Dock = DockStyle.Top;
        status.Height = AppTypography.TextHeight(38);
        status.Padding = new(12, 1, 12, 1);
        AppUi.BindBackground(footer);
        AppUi.BindBackground(actions);
        StyleButtons(actions, [(save, "Preset.Save"), (use, "Preset.Use"), (close, "Common.Close")]);
        use.Text = T("Preset.UseSaved");
        actions.SizeChanged += (_, _) =>
        {
            foreach (var button in actions.Controls.OfType<Button>())
                button.Width = Math.Min(DashboardVisual.ActionWidth(button), Math.Max(1, (actions.Width - 48) / 3));
        };
        footer.Controls.Add(actions);
        footer.Controls.Add(status);
        surface.Controls.Add(footer);
    }

    private void StyleButtons(FlowLayoutPanel group, (Button Button, string Key)[] buttons)
    {
        foreach (var (button, key) in buttons)
        {
            button.Text = T(key);
            button.AccessibleAutomationId = key.Replace(".", "", StringComparison.Ordinal);
            button.Size = new(DashboardVisual.ActionWidth(button), AppTypography.TextHeight(36));
            AppUi.Secondary(button);
            group.Controls.Add(button);
        }
    }

    private void Add(Control control, int height)
    {
        control.Height = AppTypography.TextHeight(height);
        body.Controls.Add(control);
        ResizeRows();
    }

    private void ResizeRows()
    {
        foreach (var control in body.Controls)
            control.Width = Math.Max(1, body.Width - 48);
    }

    private async Task ReloadAsync(Guid? select = null)
    {
        var loaded = await services.DownloadPresets.ReadAsync(lifetime.Token);
        if (disposed) return;
        list = loaded;
        loading = true;
        try
        {
            saved.Items.Clear();
            foreach (var entry in list) saved.Items.Add(entry.Name);
            var index = select is { } id ? list.ToList().FindIndex(entry => entry.Id == id) : (list.Count > 0 ? 0 : -1);
            saved.SelectedIndex = index;
            Edit(index >= 0 ? list[index] : null);
            status.Text = "";
        }
        finally { loading = false; }
    }

    private void Edit(DownloadPreset? entry)
    {
        if (entry is null && saved.SelectedIndex >= 0)
        {
            loading = true;
            saved.SelectedIndex = -1;
            loading = false;
        }
        editingId = entry?.Id;
        name.Text = entry?.Name ?? "";
        var options = entry?.Options ?? new();
        directory.Text = options.Directory ?? "";
        quality.SelectedIndex = options.Quality is { } id ? QualityPreset.All.ToList().FindIndex(value => value.Id == id) + 1 : 0;
        container.SelectedIndex = options.Container is { } value ? Array.IndexOf(containers, value) + 1 : 0;
        editedSubtitles = options.Subtitles;
        editedMedia = options.Media;
        editedSponsor = options.SponsorBlock;
        var values = new bool?[] { options.StoreMetadata, options.WriteSidecar, options.UsePublishDate, options.IncludeThumbnail };
        for (var index = 0; index < flags.Length; index++) flags[index].SelectedIndex = values[index] switch { true => 1, false => 2, _ => 0 };
        RefreshButtons();
    }

    private PreferredVideoContainer? SelectedContainer() => container.SelectedIndex > 0 ? containers[container.SelectedIndex - 1] : null;
    private bool? Flag(int field) => flags[field].SelectedIndex switch { 1 => true, 2 => false, _ => null };

    private DownloadPresetOptions ReadOptions() => new(
        quality.SelectedIndex > 0 ? QualityPreset.All[quality.SelectedIndex - 1].Id : null,
        SelectedContainer(), editedSubtitles, editedSponsor, Flag(0), Flag(1), Flag(2), Flag(3),
        string.IsNullOrWhiteSpace(directory.Text) ? null : directory.Text.Trim(), editedMedia);

    private void RefreshButtons()
    {
        saved.Enabled = create.Enabled = save.Enabled = !working;
        duplicate.Enabled = remove.Enabled = use.Enabled = !working && Current is not null;
        enhancements.Enabled = resetEnhancements.Enabled = !working;
        preview.Enabled = !working;
        enhancementState.Text = $"{T("Settings.Subtitles")} · {Source(editedSubtitles is not null)}  /  SponsorBlock · {Source(editedSponsor is not null)}";
    }

    private string Source(bool fromPreset) => T(fromPreset ? "Preset.Explicit" : "Preset.Inherit");

    private async Task PreviewAsync()
    {
        try
        {
            var options = ReadOptions();
            var effective = DownloadPresetLibrary.Resolve(services.Settings.Current,
                new(editingId ?? Guid.Empty, name.Text.Trim(), 1, options), MediaTimeRange.Full);
            var subtitle = effective.Subtitles.Enabled ? T("Preset.Enabled") : T("Preset.Disabled");
            var report = string.Join(Environment.NewLine,
                $"{T("Downloads.Quality")}  ·  {T($"Quality.{effective.Quality.Id}")}  ·  {Source(options.Quality is not null)}",
                $"{T("Downloads.Container")}  ·  {T($"Container.{effective.Container}")}  ·  {Source(options.Container is not null)}",
                $"{T("Preset.Destination")}  ·  {Source(options.Directory is not null)}", effective.Directory,
                $"{T("Settings.Subtitles")}  ·  {subtitle}  ·  {Source(options.Subtitles is not null)}",
                $"SponsorBlock  ·  {T($"SponsorBlockMode.{effective.SponsorBlock.Mode}")}  ·  {Source(options.SponsorBlock is not null)}",
                Fact("Settings.MetadataJson", effective.Output.StoreMetadata, options.StoreMetadata),
                Fact("Settings.SaveMetadataSidecar", effective.Output.WriteSidecar, options.WriteSidecar),
                Fact("Settings.SetFileCreationTime", effective.Output.UsePublishDate, options.UsePublishDate),
                Fact("Settings.Thumbnails", effective.Output.IncludeThumbnail, options.IncludeThumbnail));
            using var dialog = AppMessageBox.Confirmation(T("Preset.EffectivePreview"), report, T("Common.Close"),
                T("Common.Cancel"), "NamedPresetEffectivePreview");
            dialog.Size = new(Math.Max(620, dialog.Size.Width), AppTypography.TextHeight(430));
            await dialog.ShowDialog(this);
        }
        catch (Exception error) when (error is DownloadOptionException or ArgumentException or IOException or InvalidDataException)
        {
            status.Text = T(error is DownloadOptionException invalid
                ? DownloadOptionCompatibilityValidator.MessageKey(invalid.Issue) : "Preset.Invalid");
        }

        string Fact(string key, bool value, bool? stored) =>
            $"{T(key)}  ·  {T(value ? "Preset.Enabled" : "Preset.Disabled")}  ·  {Source(stored.HasValue)}";
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (working) return;
        working = true;
        RefreshButtons();
        try { await action(); }
        catch (OperationCanceledException) when (disposed) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
        {
            if (!disposed)
                status.Text = T(error.Message is "Preset.DuplicateName" or "Preset.Changed" or "Preset.LocalProfile" ? error.Message : "Preset.Invalid");
            services.Logger.Error("Named download presets could not be read or saved.", error);
        }
        finally
        {
            if (!disposed) { working = false; RefreshButtons(); }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            lifetime.Cancel();
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
