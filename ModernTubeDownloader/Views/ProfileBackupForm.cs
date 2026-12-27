using ModernFormsNext;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed class ProfileBackupForm : ProfileDataForm
{
    private readonly Dictionary<ProfileCategory, CheckBox> categories = [];
    private readonly TextBox directory, archive;
    private readonly NumericUpDown days, keep;
    private readonly Button restore;
    private readonly Label summary, checkpoint;
    private ProfileRestorePreview? preview;

    internal ProfileBackupForm(AppServices app) : base(app, "ProfileBackup", "Data.Backup")
    {
        var current = app.Backups.Options;
        checkpoint = Note("ProfileCheckpoint", heading: true);
        PresentCheckpoint();
        Note("ProfileScope", T("Data.Exclusions"));
        foreach (var (group, key) in new (ProfileCategory, string)[]
        {
            (ProfileCategory.Settings, "Nav.Settings"), (ProfileCategory.Presets, "Preset.Title"),
            (ProfileCategory.Queue, "Downloads.QueueTitle"), (ProfileCategory.History, "Nav.History"),
            (ProfileCategory.Batch, "Other.Batch.Title"), (ProfileCategory.Live, "Nav.Live"),
            (ProfileCategory.Lists, "Notification.SavedLists"), (ProfileCategory.Watches, "Data.Watches")
        })
        {
            var check = Option("Profile" + group, T(key));
            check.Checked = current.Categories.HasFlag(group);
            check.CheckedChanged += (_, _) => InvalidatePreview();
            categories.Add(group, check);
        }
        directory = Field("ProfileDirectory", "Preset.Destination", new AppThemeTextBox { Text = current.Directory });
        Line(Command("ProfileBrowse", "Settings.Browse", BrowseAsync),
            Command("ProfileCreate", "Data.Create", CreateAsync, true));
        days = Number("ProfileDays", "Data.Days", 0, 365);
        days.Value = current.IntervalDays;
        keep = Number("ProfileKeep", "Data.Keep", 1, 100);
        keep.Value = current.Keep;
        Line(Command("ProfileSave", "Settings.Save", async token =>
        {
            await App.Backups.ConfigureAsync(Options(), token);
            Report(T("Settings.Saved"));
        }));
        Note("ProfileRecovery", T("Data.Restore"), true);
        archive = Field("ProfileArchive", "Data.Backup", new AppThemeTextBox { Placeholder = "*.mtdbackup" });
        archive.TextChanged += (_, _) => InvalidatePreview();
        Line(Command("ProfilePick", "Common.OpenFile", PickAsync),
            Command("ProfilePreview", "Dashboard.Preview", InspectAsync));
        summary = Note("ProfileSummary");
        restore = Command("ProfileRestore", "Data.Restore", RestoreAsync, true);
        restore.Enabled = false;
        Line(restore);
    }

    private ProfileCategory Selected => categories.Where(pair => pair.Value.Checked)
        .Aggregate((ProfileCategory)0, (mask, pair) => mask | pair.Key);

    private ProfileBackupOptions Options() => new(directory.Text.Trim(), Selected, (int)days.Value, (int)keep.Value);

    private string Names(ProfileCategory mask) => mask == 0 ? "—" :
        string.Join(", ", categories.Where(pair => mask.HasFlag(pair.Key)).Select(pair => pair.Value.Text));

    private void InvalidatePreview()
    {
        preview = null;
        restore.Enabled = false;
        summary.Text = "";
        ArrangeRows();
    }

    private void PresentCheckpoint()
    {
        var result = App.Backups.Restore;
        checkpoint.Text = result.Status switch
        {
            ProfileRestoreStatus.Prepared => T("Data.Prepared"),
            ProfileRestoreStatus.Restored => T("Batch.Filter.Completed") + $" · {result.Before} → {result.After}",
            ProfileRestoreStatus.Cancelled => T("Data.Cancelled"),
            ProfileRestoreStatus.RolledBack => T("Data.Rollback"),
            _ => ""
        };
    }

    private async Task BrowseAsync(CancellationToken token)
    {
        var picker = new FolderBrowserDialog { Title = T("Preset.Destination"), InitialDirectory = directory.Text };
        if (await picker.ShowDialog(this) == DialogResult.OK && !token.IsCancellationRequested && picker.SelectedPath is { } path)
            directory.Text = path;
    }

    private async Task PickAsync(CancellationToken token)
    {
        var picker = new OpenFileDialog { Title = T("Data.Backup") };
        picker.AddFilter("MTD", "*.mtdbackup");
        if (await picker.ShowDialog(this) == DialogResult.OK && !token.IsCancellationRequested && picker.FileName is { } path)
            archive.Text = path;
    }

    private async Task CreateAsync(CancellationToken token)
    {
        InvalidatePreview();
        var result = await App.Backups.CreateAsync(Options(), token);
        if (IsClosed) return;
        archive.Text = result.Path;
        Report($"{T("Batch.Filter.Completed")} · {result.Count} · {result.Bytes:N0} B · {T("Batch.Status.Skipped")} {result.Excluded}");
        Reveal(archive);
    }

    private async Task InspectAsync(CancellationToken token)
    {
        InvalidatePreview();
        var selection = Selected;
        var path = archive.Text.Trim();
        var result = await App.Backups.PreviewAsync(path, selection, token);
        if (IsClosed || selection != Selected || archive.Text.Trim() != path) return;
        preview = result;
        summary.Text = string.Join("\n",
            $"{T("Data.Backup")} · {Names(result.Available)}",
            $"{T("Data.Restore")} · {Names(result.Categories)} · {result.Before} → {result.After}",
            $"{T("Data.Required")} · {Names(result.MissingDependencies)}",
            T("Data.Conflicts", result.Conflicts, result.StalePaths, Flag(result.DifferentComputer)),
            $"{T("Tools.Storage.Reason.Active")} · {Flag(result.Active)} · {T("Batch.Status.Skipped")} {result.Excluded}",
            ReplacementNotice(result.Categories));
        restore.Enabled = result.CanRestore;
        Reveal(summary);
    }

    private string ReplacementNotice(ProfileCategory mask) =>
        mask.HasFlag(ProfileCategory.Lists) && !mask.HasFlag(ProfileCategory.Watches)
            ? T("Data.ResetWatches") + "\n" + T("Data.Replace")
            : T("Data.Replace");

    private async Task RestoreAsync(CancellationToken token)
    {
        if (preview is not { CanRestore: true } reviewed) return;
        var question = $"{Names(reviewed.Categories)} · {reviewed.Before} → {reviewed.After}\n{ReplacementNotice(reviewed.Categories)}";
        InvalidatePreview();
        if (!await ApproveAsync("ProfileConsent", question, "Data.Restore", token)) return;
        await App.Backups.PrepareAsync(reviewed, true, token);
        if (IsClosed) return;
        PresentCheckpoint();
        Reveal(checkpoint);
    }
}
