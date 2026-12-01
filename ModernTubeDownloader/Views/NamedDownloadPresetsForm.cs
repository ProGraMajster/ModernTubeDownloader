using ModernFormsNext;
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
    private readonly Button enhancements = new(), resetEnhancements = new();
    private readonly Label status = AppUi.Muted(), enhancementState = AppUi.Muted();
    private readonly PreferredVideoContainer[] containers = Enum.GetValues<PreferredVideoContainer>();
    private readonly CancellationTokenSource lifetime = new();
    private IReadOnlyList<DownloadPreset> list = [];
    private Guid? editingId;
    private SubtitleOptions? editedSubtitles;
    private SponsorBlockOptions? editedSponsor;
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
        AddButtons((create, "Preset.New"), (duplicate, "Preset.Duplicate"), (remove, "Preset.Remove"));
        AddInput(name, T("Preset.Name"));
        AddInput(quality, T("Settings.DefaultQuality"));
        AddInput(container, T("Settings.DefaultContainer"));
        AddInput(directory, T("Batch.OutputDirectory"));
        name.Placeholder = T("Preset.Name");
        directory.Placeholder = T("Preset.Inherit");
        quality.Items.Add(T("Preset.Inherit"));
        foreach (var value in QualityPreset.All) quality.Items.Add(T($"Quality.{value.Id}"));
        container.Items.Add(T("Preset.Inherit"));
        foreach (var value in containers) container.Items.Add(T($"Container.{value}"));
        foreach (var (picker, key) in flags.Zip(new[]
                 { "Settings.MetadataJson", "Settings.SaveMetadataSidecar", "Settings.SetFileCreationTime", "Settings.Thumbnails" }))
        {
            AddInput(picker, T(key));
            picker.Items.Add(T("Preset.Inherit"));
            picker.Items.Add(T("Preset.Enabled"));
            picker.Items.Add(T("Preset.Disabled"));
        }
        AddButtons((enhancements, "Advanced.Title"), (resetEnhancements, "Advanced.UseDefaults"));
        Add(enhancementState, 30);
        AddFooter();
        use.Visible = canUse;
        AppUi.Primary(save);
        AppUi.Primary(use);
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
                SelectedContainer() ?? services.Settings.Current.PreferredVideoContainer);
            if (await form.ShowDialog(this) != DialogResult.OK || disposed) return;
            editedSubtitles = form.Subtitles;
            editedSubtitles.AdditionalData = null;
            editedSponsor = form.SponsorBlock;
            editedSponsor.AdditionalData = null;
            RefreshButtons();
        };
        resetEnhancements.Click += (_, _) => { editedSubtitles = null; editedSponsor = null; RefreshButtons(); };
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
        return string.Join(Environment.NewLine, lines);
    }

    internal static async Task<bool> ConfirmAsync(AppServices services, Form owner, EffectiveDownloadPreset preset)
    {
        var text = services.Localization;
        using var confirm = AppMessageBox.Confirmation(text["Preset.Title"], Describe(services, preset),
            text["Preset.Use"], text["Common.Cancel"], "NamedPresetConfirm");
        confirm.Size = new(Math.Max(620, confirm.Size.Width), AppTypography.TextHeight(430));
        return await confirm.ShowDialog(owner) == DialogResult.Yes;
    }

    private void AddInput(Control control, string label)
    {
        var heading = AppUi.Muted(label);
        heading.AutoEllipsis = true;
        Add(heading, 22);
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
        string.IsNullOrWhiteSpace(directory.Text) ? null : directory.Text.Trim());

    private void RefreshButtons()
    {
        saved.Enabled = create.Enabled = save.Enabled = !working;
        duplicate.Enabled = remove.Enabled = use.Enabled = !working && Current is not null;
        enhancements.Enabled = resetEnhancements.Enabled = !working;
        enhancementState.Text = editedSubtitles is null && editedSponsor is null ? T("Preset.Inherit") : T("Advanced.Title");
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
                status.Text = T(error.Message is "Preset.DuplicateName" or "Preset.Changed" ? error.Message : "Preset.Invalid");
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
