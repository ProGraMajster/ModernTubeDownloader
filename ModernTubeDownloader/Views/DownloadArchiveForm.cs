using ModernFormsNext;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Views;

internal sealed class DownloadArchiveForm : Form
{
    private readonly DownloadArchiveService service;
    private readonly LocalizationService text;
    private readonly string name;
    private readonly TextBox search = new();
    private readonly ComboBox entries = new();
    private readonly Label status = AppUi.Muted();
    private readonly CancellationTokenSource lifetime = new();
    private IReadOnlyList<DownloadArchiveEntry> rows = [];
    private int refreshRevision;

    internal DownloadArchiveForm(DownloadArchiveService service, LocalizationService text, string name)
    {
        this.service = service;
        this.text = text;
        this.name = name;
        Text = text["Archive.Title"] + " · " + name;
        Size = new(630, 260);
        AppBranding.Apply(this);
        var caption = AppUi.Muted(text["Archive.Search"]);
        caption.SetBounds(18, 12, 585, 25);
        search.SetBounds(18, 41, 570, 32);
        AppUi.Input(search);
        search.TextChanged += async (_, _) => await RefreshAsync();
        entries.SetBounds(18, 81, 570, 34);
        status.SetBounds(18, 167, 570, 44);
        status.Multiline = true;
        Controls.AddRange([caption, search, entries, status]);
        AddButton("Archive.Import", 18, ImportAsync);
        AddButton("Archive.Export", 158, ExportAsync);
        AddButton("Archive.Remove", 298, RemoveAsync);
        AddButton("Common.Close", 438, () => { Close(); return Task.CompletedTask; });
        Shown += async (_, _) => await RefreshAsync();
    }

    private void AddButton(string label, int x, Func<Task> action)
    {
        var button = new Button { Text = text[label] };
        button.SetBounds(x, 123, 130, 35);
        AppUi.Secondary(button);
        button.Click += async (_, _) =>
        {
            button.Enabled = false;
            try { await action(); }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            { status.Text = text[error.Message.StartsWith("Archive.", StringComparison.Ordinal) ? error.Message : "Error.Generic"]; }
            finally { if (!lifetime.IsCancellationRequested) button.Enabled = true; }
        };
        Controls.Add(button);
    }

    private async Task RefreshAsync()
    {
        var ticket = ++refreshRevision;
        try
        {
            var result = await service.SearchAsync(name, search.Text, 100, lifetime.Token);
            if (lifetime.IsCancellationRequested || ticket != refreshRevision) return;
            rows = result;
            entries.Items.Clear();
            foreach (var row in rows) entries.Items.Add($"{row.Identity.Provider} {row.Identity.MediaId} · {text["Archive." + row.Origin]}");
            if (rows.Count > 0) entries.SelectedIndex = 0;
            status.Text = text.Get("Archive.SearchResults", rows.Count);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        { if (ticket == refreshRevision) status.Text = text["Archive.InvalidStore"]; }
    }

    private async Task ImportAsync()
    {
        var picker = new OpenFileDialog();
        picker.AddFilter("TXT", "*.txt");
        if (await picker.ShowDialog(this) != DialogResult.OK || picker.FileName is not { } path) return;
        var result = await service.ImportAsync(name, path, lifetime.Token);
        await RefreshAsync();
        status.Text = text.Get("Archive.ImportResult", result.Added, result.Ignored);
    }

    private async Task ExportAsync()
    {
        var picker = new SaveFileDialog { FileName = $"{name}-archive.txt", DefaultExtension = "txt" };
        picker.AddFilter("TXT", "*.txt");
        if (await picker.ShowDialog(this) == DialogResult.OK && picker.FileName is { } path)
            await service.ExportAsync(name, path, lifetime.Token);
    }

    private async Task RemoveAsync()
    {
        if (entries.SelectedIndex is var index && index >= 0 && index < rows.Count)
        {
            var selected = rows[index];
            using var confirm = AppMessageBox.Confirmation(Text, text["Archive.RemoveConfirm"], text["Archive.Remove"], text["Common.Cancel"], "ConfirmArchiveRemove");
            if (await confirm.ShowDialog(this) != DialogResult.Yes) return;
            await service.RemoveAsync(name, selected.Identity, lifetime.Token);
            await RefreshAsync();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { lifetime.Cancel(); lifetime.Dispose(); }
        base.Dispose(disposing);
    }
}
