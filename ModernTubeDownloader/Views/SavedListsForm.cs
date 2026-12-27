using ModernFormsNext;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class SavedListsForm : ProfileDataForm
{
    private const int PageSize = 12;
    private readonly ComboBox sources, presets;
    private readonly TextBox url, archive;
    private readonly CheckBox watch, pause, automatic, changesOnly;
    private readonly NumericUpDown interval, maximum, timeout, limit;
    private readonly Button remove, refresh, inspect, previous, next, prepare, save;
    private readonly Label info, page;
    private readonly CheckBox[] choices = new CheckBox[PageSize];
    private readonly HashSet<int> selected = [];
    private IReadOnlyList<SavedListSource> known = [];
    private IReadOnlyList<DownloadPreset> library = [];
    private SavedListSource? current;
    private SavedListReview? review;
    private IReadOnlyList<SavedListRow> visible = [];
    private int offset;
    private bool filling;

    internal SavedListsForm(AppServices app, Guid? selectedId = null) : base(app, "SavedLists", "Notification.SavedLists")
    {
        sources = Field("ListSource", "Notification.SavedLists", new ComboBox());
        info = Note("ListInfo");
        inspect = Command("ListInspect", "Dashboard.Preview", token => LoadReviewAsync(false, token));
        refresh = Command("ListRefresh", "Diagnostics.Center.Refresh", token => LoadReviewAsync(true, token));
        remove = Command("ListRemove", "Common.Remove", RemoveAsync);
        Line(refresh, inspect, remove);
        Note("ListPolicy", T("Data.ListScope"));
        url = Field("ListUrl", "ExpertVideo.Url", new AppThemeTextBox { Placeholder = "https://www.youtube.com/playlist?list=…" });
        presets = Field("ListPreset", "Preset.Title", new ComboBox());
        archive = Field("ListArchive", "Archive.Name", new AppThemeTextBox());
        maximum = Number("ListMax", "Data.Max", 1, 50000);
        timeout = Number("ListTimeout", "Data.Timeout", 10, 1800);
        watch = Option("ListWatch", T("Data.Watch"));
        interval = Number("ListInterval", "Data.Interval", 15, 10080);
        pause = Option("ListPause", T("Batch.Paused"));
        automatic = Option("ListAuto", T("Data.Auto"));
        limit = Number("ListLimit", "Data.Limit", 1, 30);
        save = Command("ListSave", "Settings.Save", SaveAsync, true);
        Line(save);
        changesOnly = Option("ListChanges", T("Data.Changes"));
        page = Note("ListPage", heading: true);
        previous = Command("ListPrevious", "Batch.Previous", _ => Move(-PageSize));
        next = Command("ListNext", "Batch.Next", _ => Move(PageSize));
        Line(previous, next);
        for (int i = 0; i < choices.Length; i++)
        {
            var slot = i;
            choices[i] = Option("ListRow" + i, "");
            choices[i].CheckedChanged += (_, _) => Toggle(slot);
        }
        prepare = Command("ListPrepare", "Data.Prepare", PrepareAsync, true);
        Line(prepare);
        sources.SelectedIndexChanged += (_, _) =>
        {
            if (!filling) Edit(sources.SelectedIndex > 0 ? known[sources.SelectedIndex - 1] : null);
        };
        watch.CheckedChanged += (_, _) =>
        {
            if (!watch.Checked) pause.Checked = automatic.Checked = false;
            UpdateActions();
        };
        foreach (var input in new[] { interval, maximum, timeout, limit }) input.ValueChanged += (_, _) => UpdateActions();
        pause.CheckedChanged += (_, _) => UpdateActions();
        automatic.CheckedChanged += (_, _) => UpdateActions();
        changesOnly.CheckedChanged += (_, _) => Filter();
        presets.SelectedIndexChanged += (_, _) => UpdateActions();
        archive.TextChanged += (_, _) => UpdateActions();
        Edit(null);
        save.Enabled = false;
        Shown += async (_, _) => await RunAsync(token => ReloadAsync(selectedId, token));
    }

    private async Task ReloadAsync(Guid? id, CancellationToken token)
    {
        var entries = await App.SavedLists.ReadAsync(token);
        var options = await App.DownloadPresets.ReadAsync(token);
        if (IsClosed) return;
        known = entries;
        library = options;
        filling = true;
        try
        {
            sources.Items.Clear();
            sources.Items.Add(T("Preset.New"));
            foreach (var source in known) sources.Items.Add(source.Title);
            presets.Items.Clear();
            presets.Items.Add(T("Preset.Inherit"));
            foreach (var preset in library) presets.Items.Add(preset.Name);
            sources.SelectedIndex = known.ToList().FindIndex(source => source.Id == id) + 1;
        }
        finally { filling = false; }
        Edit(known.FirstOrDefault(source => source.Id == id));
    }

    private void Edit(SavedListSource? source)
    {
        current = source;
        refresh.Visible = inspect.Visible = remove.Visible = source is not null;
        var options = source?.Options ?? new SavedListOptions();
        url.Text = source?.Url ?? "";
        url.ReadOnly = source is not null;
        if (presets.Items.Count > 0)
            presets.SelectedIndex = options.PresetId is null ? 0 :
                library.Any(p => p.Id == options.PresetId) ? library.ToList().FindIndex(p => p.Id == options.PresetId) + 1 : -1;
        archive.Text = options.Archive;
        interval.Value = options.IntervalMinutes;
        maximum.Value = options.MaxItems;
        timeout.Value = options.TimeoutSeconds;
        limit.Value = options.AutoLimit;
        watch.Checked = options.Enabled;
        pause.Checked = options.Paused;
        automatic.Checked = options.AutoAdd;
        info.Text = source is null ? "" : Describe(source);
        review = null;
        selected.Clear();
        Filter();
    }

    private string Describe(SavedListSource source)
    {
        string Time(DateTimeOffset? date) => date?.ToLocalTime().ToString("g", App.Localization.Culture) ?? "—";
        var key = source.Status switch
        {
            SavedListStatus.Pending => "Batch.Status.Pending",
            SavedListStatus.Baseline => "Data.Baseline",
            SavedListStatus.Complete => "Maintenance.Complete",
            SavedListStatus.Partial => "Maintenance.Partial",
            SavedListStatus.Offline => "Data.Offline",
            SavedListStatus.TimedOut => "MediaVerification.Timeout",
            SavedListStatus.Cancelled => "Status.Cancelled",
            SavedListStatus.RateLimited => "Data.Rate",
            SavedListStatus.Unavailable => "Playlist.Unavailable",
            _ => "Batch.Status.Failed"
        };
        return $"{T(key)} · {source.Progress:N0} · {T("Data.Watches")} · {T(!source.Options.Enabled ? "Preset.Disabled" :
            source.Options.Paused ? "Batch.Paused" : "Preset.Enabled")}\n" +
            $"{T("Dashboard.LastCheck")} · {Time(source.LastAttempt)} · {T("Data.Next")} · {Time(source.NextAttempt ?? source.RetryAfter)}";
    }

    private SavedListOptions Options() => new((int)interval.Value, (int)maximum.Value, (int)timeout.Value,
        archive.Text.Trim(), presets.SelectedIndex switch
        {
            > 0 => library[presets.SelectedIndex - 1].Id,
            < 0 => current?.Options.PresetId,
            _ => null
        },
        watch.Checked, watch.Checked && pause.Checked, watch.Checked && automatic.Checked, (int)limit.Value);

    private void UpdateActions()
    {
        if (filling) return;
        var canSave = presets.SelectedIndex >= 0 || current is { Options.Enabled: true } && !watch.Checked;
        var canReview = current is not null && Options() == current.Options;
        var monitoring = current?.HasBaseline == true && watch.Checked;
        save.Enabled = canSave;
        remove.Enabled = current is not null;
        refresh.Enabled = inspect.Enabled = canReview;
        watch.Enabled = current?.HasBaseline == true;
        pause.Enabled = automatic.Enabled = interval.Enabled = monitoring;
        limit.Enabled = monitoring && automatic.Checked;
        prepare.Enabled = canReview && review?.Approval is not null && selected.Count is > 0 and <= 30;
        previous.Enabled = offset > 0;
        next.Enabled = offset + PageSize < visible.Count;
    }

    private string Details(SavedListApproval value) =>
        $"{(string.IsNullOrEmpty(value.Preset) ? T("Preset.Inherit") : value.Preset)} · " +
        $"{value.Quality} · {value.Container} · {T("Archive.Title")} {value.Archive}\n{value.Directory}";

    private async Task SaveAsync(CancellationToken token)
    {
        var options = Options();
        var source = current;
        if (options.AutoAdd && !(source is not null && options.Paused && options == (source.Options with { Paused = true })))
        {
            if (source is null) return;
            var approval = await App.SavedLists.PreviewAsync(source.Id, options, token);
            if (!await ApproveAsync("ListAutoConsent",
                $"{source.Url}\n{T("Data.Auto")} · {options.AutoLimit}\n{Details(approval)}", "Settings.Save", token)) return;
            options = options with { Approval = approval };
        }
        var result = source is null ? await App.SavedLists.SaveAsync(url.Text, options, token) :
            await App.SavedLists.ConfigureAsync(source.Id, options, token);
        await ReloadAsync(result.Id, token);
        Report(T("Settings.Saved"));
        Reveal(info);
    }

    private async Task RemoveAsync(CancellationToken token)
    {
        if (current is not { } source || !await ApproveAsync("ListRemoveConsent",
            T("Common.Remove") + " · " + source.Url + "?", "Common.Remove", token)) return;
        await App.SavedLists.RemoveAsync(source.Id, token);
        await ReloadAsync(null, token);
    }

    private async Task LoadReviewAsync(bool online, CancellationToken token)
    {
        if (current is not { } source) return;
        if (Options() != source.Options) { Report(T("Settings.Save")); return; }
        var result = online ? await App.SavedLists.RefreshAsync(source.Id, token) :
            await App.SavedLists.ReviewAsync(source.Id, token);
        if (IsClosed) return;
        await ReloadAsync(result.Source.Id, token);
        if (IsClosed || current?.Revision != result.Source.Revision) { Report(T("Preset.Changed")); return; }
        review = result;
        Filter();
        Report(result.Approval is null ? T("Preset.Invalid") : info.Text.Split('\n')[0]);
        Reveal(page);
    }

    private void Filter()
    {
        selected.Clear();
        visible = review?.Rows ?? [];
        if (changesOnly.Checked)
            visible = visible.Where(row => row.Change != SavedListChange.None || row.Local.HasFlag(SavedListLocal.Missing)).ToArray();
        offset = 0;
        RenderPage();
    }

    private Task Move(int count)
    {
        offset += count;
        RenderPage();
        Reveal(page);
        return Task.CompletedTask;
    }

    private void Toggle(int slot)
    {
        if (filling || offset + slot >= visible.Count) return;
        var row = visible[offset + slot];
        if (!row.CanPrepare) return;
        if (choices[slot].Checked)
        {
            if (selected.Count >= 30) { choices[slot].Checked = false; Report(T("Data.Prepare")); return; }
            selected.Add(row.Position);
        }
        else selected.Remove(row.Position);
        UpdatePageCaption();
        UpdateActions();
    }

    private void UpdatePageCaption() => page.Text = review is null ? "" :
        T("Sources.Page", offset / PageSize + 1, Math.Max(1, (visible.Count + PageSize - 1) / PageSize), visible.Count)
        + $" · {T("Common.Select")} {selected.Count}/30";

    private void RenderPage()
    {
        filling = true;
        try
        {
            UpdatePageCaption();
            for (int i = 0; i < choices.Length; i++)
            {
                var check = choices[i];
                check.Visible = offset + i < visible.Count;
                if (!check.Visible) continue;
                var row = visible[offset + i];
                check.Text = check.AccessibleName = Describe(row);
                check.Checked = row.CanPrepare && selected.Contains(row.Position);
                check.Enabled = row.CanPrepare;
            }
        }
        finally { filling = false; }
        UpdateActions();
        ArrangeRows();
    }

    private string Describe(SavedListRow row)
    {
        var facts = new List<string> { $"{row.PreviousPosition?.ToString() ?? "—"} → {row.Position}", row.Title,
            $"{row.MediaId} (×{row.Occurrence})" };
        void Provider(SavedListChange flag, string key) { if (row.Change.HasFlag(flag)) facts.Add(T(key)); }
        Provider(SavedListChange.Added, "Data.Added");
        Provider(SavedListChange.Removed, "Data.Removed");
        Provider(SavedListChange.Moved, "Data.Moved");
        Provider(SavedListChange.Renamed, "Data.Renamed");
        Provider(SavedListChange.Unavailable, "Playlist.Unavailable");
        Provider(SavedListChange.Ambiguous, "HistoryLocationAudit.Multiple");
        Provider(SavedListChange.Returned, "Data.Returned");
        void Local(SavedListLocal flag, string key) { if (row.Local.HasFlag(flag)) facts.Add(T(key)); }
        Local(SavedListLocal.Queued, "Batch.Filter.Queued");
        Local(SavedListLocal.History, "Nav.History");
        Local(SavedListLocal.Archived, "Archive.Title");
        Local(SavedListLocal.Present, "HistoryLocationAudit.Present");
        Local(SavedListLocal.Missing, "Join.Missing");
        Local(SavedListLocal.Unconfirmed, "HistoryLocationAudit.Unconfirmed");
        return string.Join(" · ", facts);
    }

    private async Task PrepareAsync(CancellationToken token)
    {
        if (review is not { Approval: { } approval } result || Options() != result.Source.Options || selected.Count == 0) return;
        var positions = selected.ToHashSet();
        var question = $"{T("Data.Prepare")} · {string.Join(", ", positions.Order())}\n{Details(approval)}";
        if (!await ApproveAsync("ListBatchConsent", question, "Data.Prepare", token)) return;
        await App.SavedLists.PrepareAsync(result, positions, token);
        if (IsClosed) return;
        Edit(result.Source);
        Report(T("Other.Batch.Title") + " · " + T("Batch.Paused") + " · " + positions.Count);
        Reveal(info);
    }
}
