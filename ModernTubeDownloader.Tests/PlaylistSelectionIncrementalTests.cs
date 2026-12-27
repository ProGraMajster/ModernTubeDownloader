using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Views;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PlaylistIncrementalSingleToggleReadsAtMostOnePage(bool scoped, bool checkedAll)
    {
        using var host = ModernFormsTestHost.Create();
        using var view = new PlaylistPreviewControl(new LocalizationService("en"), inspect: Ready);
        var entries = new CountedPlaylist(4096);
        Ui(host, () =>
        {
            host.Show(view, 1100, 620);
            view.ShowPlaylist(IncrementalPlaylist(entries), "best", requireChecks: checkedAll);
        });
        if (checkedAll)
        {
            var checks = view.Selection!.CheckEntriesAsync(Enumerable.Range(0, entries.Count), Ready, null, default);
            Pump(host, () => checks.IsCompletedSuccessfully);
        }
        SetIncrementalScope(host, view, scoped ? new(MinBytes: 100, BreakMatch: "duration>=60", MaxAccepted: 100) : null);
        Assert.Equal(!checkedAll, Find<Button>(view, "PlaylistCheckNext").Enabled);
        var first = Find<CheckBox>(view, "PlaylistEntryToggle1");
        foreach (var value in new[] { false, true })
        {
            entries.Reset();
            Ui(host, () => first.Checked = value);
            // Besides the changed row only the current page (40 labels) may need new scope badges.
            Assert.InRange(entries.Reads, 0, 44);
            Assert.Equal(value ? entries.Count : entries.Count - 1, view.Selection!.SelectedCount);
            Assert.Equal(!checkedAll, Find<Button>(view, "PlaylistCheckNext").Enabled);
        }

        static Task<PlaylistFormatCheck> Ready(PlaylistEntry row, CancellationToken token) =>
            Task.FromResult(new PlaylistFormatCheck(PlaylistCheckState.Ready));
    }

    [Fact]
    public void PlaylistIncrementalCountsAndOrderMatchFullEvaluationAfterPageGroupArchiveAndFilterChanges()
    {
        using var host = ModernFormsTestHost.Create();
        var text = new LocalizationService("pl");
        using var view = new PlaylistPreviewControl(text);
        var entries = new CountedPlaylist(257).ToArray();
        entries[6] = entries[6] with { Availability = "private" };
        entries[42] = entries[42] with { MetadataOnly = true };
        Ui(host, () =>
        {
            host.Show(view, 1100, 620);
            view.ShowPlaylist(IncrementalPlaylist(entries), "best");
        });
        var selection = view.Selection!;
        foreach (var policy in new YtDlpSelectionIntent[]
        {
            new(MinBytes: 100, BreakMatch: "duration>=60", MaxAccepted: 4),
            new(Items: "53:1:-1,1:50,60", Match: "duration>=60", MaxAccepted: 7),
            new(Items: "1:60", BreakMatch: "duration>=60"),
            new(Lazy: true, MinBytes: 100)
        })
        {
            SetIncrementalScope(host, view, policy);
            Verify();
            Toggle(1);
            Toggle(4);
            Toggle(9);
            Toggle(16);
            Click(host, view, "PlaylistNextPageButton");
            Toggle(47);
            Toggle(53);
            Click(host, view, "PlaylistClearSelectionButton");
            Verify();
            Toggle(47);
            Toggle(53);
            selection.SetArchiveExclusions([entries[46].Id]);
            SetIncrementalScope(host, view, policy);
            Verify();
            selection.SetArchiveExclusions(null);
            Click(host, view, "PlaylistSelectAllButton");
            Click(host, view, "PlaylistPreviousPageButton");
            Verify();

            void Toggle(int position)
            {
                var check = Find<CheckBox>(view, "PlaylistEntryToggle" + position);
                Ui(host, () => check.Checked = !check.Checked);
                Verify();
            }

            void Verify()
            {
                var selected = Enumerable.Range(0, entries.Length).Where(selection.IsSelected).ToArray();
                var expected = YtDlpSelectionPolicy.Evaluate(entries, policy, false, selected.Where(selection.CanAdmit).ToHashSet());
                Assert.Equal(selected.Length, selection.SelectedCount);
                var summary = text.Get("Selection.Summary", expected.Accepted.Count, entries.Length - expected.Accepted.Count,
                    expected.Outcomes.Count(item => item == SelectionDisposition.Unknown), entries.Length);
                if (expected.Partial) summary += " · " + text["Selection.Partial"];
                Assert.Equal(summary, Find<Label>(view, "PlaylistSelectedCount").Text);
                Assert.Equal(expected.Accepted.Count > 0, Find<Button>(view, "PlaylistAddSelectedButton").Enabled);
                Assert.Equal(expected.Outcomes, Enumerable.Range(0, entries.Length).Select(i => view.ScopeAt(i)!.Value));
                Assert.Equal(expected.StoppedByFilter, selection.Preview(policy).StoppedByFilter);
                Assert.Equal(expected.Accepted.Select(i => entries[i].Id),
                    selection.CreateQueueItems(QualityPreset.All[0], scope: policy).Select(item => item.VideoId));
            }
        }
        var random = new YtDlpSelectionIntent(Randomize: true, MaxAccepted: 9);
        SetIncrementalScope(host, view, random);
        Ui(host, () => Find<CheckBox>(view, "PlaylistEntryToggle1").Checked = false);
        var reviewed = selection.Preview(random);
        Assert.Equal(reviewed.Outcomes, Enumerable.Range(0, entries.Length).Select(i => view.ScopeAt(i)!.Value));
        Assert.Equal(reviewed.Accepted.Select(i => entries[i].Id),
            selection.CreateQueueItems(QualityPreset.All[0], scope: random).Select(item => item.VideoId));
        SetIncrementalScope(host, view, null);
        Assert.Null(view.ScopeAt(0));
        Assert.Equal(text.Get("Playlist.SelectedCount", entries.Length - 3, entries.Length), Find<Label>(view, "PlaylistSelectedCount").Text);
    }

    [Fact]
    public void PlaylistIncrementalCheckCancellationRetryAndLateReplyCannotChangeReplacementSource()
    {
        using var host = ModernFormsTestHost.Create();
        var response = new TaskCompletionSource<PlaylistFormatCheck>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;
        using var view = new PlaylistPreviewControl(new LocalizationService("en"), inspect: (_, _) =>
        {
            var task = response.Task;
            Interlocked.Increment(ref entered);
            return task;
        });
        Ui(host, () =>
        {
            var form = new Form();
            view.Dock = DockStyle.Fill;
            form.Controls.Add(view);
            host.Show(form, 1100, 620);
            view.ShowPlaylist(IncrementalPlaylist(new CountedPlaylist(1)), "best", requireChecks: true);
        });
        var first = view.Selection!;
        var add = Find<Button>(view, "PlaylistAddSelectedButton");
        var next = Find<Button>(view, "PlaylistCheckNext");
        SetIncrementalScope(host, view, new(MinBytes: 100));
        Assert.False(add.Enabled);
        Click(host, view, "PlaylistCheckNext");
        Pump(host, () => Volatile.Read(ref entered) == 1);
        Click(host, view, "PlaylistCancelCheck");
        response.SetResult(new(PlaylistCheckState.Ready));
        Pump(host, () => next.Enabled);
        Assert.Equal(PlaylistCheckState.Cancelled, first.CheckAt(0).State);
        Assert.False(add.Enabled);
        response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Click(host, view, "PlaylistCheckNext");
        Pump(host, () => Volatile.Read(ref entered) == 2);
        response.SetResult(new(PlaylistCheckState.Failed));
        Pump(host, () => Find<Button>(view, "PlaylistEntryInfo1").Visible && !first.IsChecking);
        Assert.False(next.Enabled);
        Assert.False(add.Enabled);
        response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Click(host, view, "PlaylistEntryInfo1");
        Pump(host, () => Volatile.Read(ref entered) == 3);
        Ui(host, () => Find<CheckBox>(view, "PlaylistEntryToggle1").Checked = false);
        response.SetResult(new(PlaylistCheckState.Ready));
        Pump(host, () => !Find<Button>(view, "PlaylistCancelCheck").Enabled);
        Assert.False(add.Enabled);
        Ui(host, () => Find<CheckBox>(view, "PlaylistEntryToggle1").Checked = true);
        Pump(host, () => add.Enabled);
        Assert.Equal(SelectionDisposition.Accepted, view.ScopeAt(0));
        response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Click(host, view, "PlaylistCheckSelected");
        Pump(host, () => Volatile.Read(ref entered) == 4);
        Ui(host, () => view.ShowPlaylist(IncrementalPlaylist(new CountedPlaylist(2)), "best", requireChecks: true));
        response.SetResult(new(PlaylistCheckState.Ready));
        Pump(host, () => !first.IsChecking);
        Assert.NotSame(first, view.Selection);
        Assert.Equal(2, view.Selection!.SelectedCount);
        Assert.Equal(PlaylistCheckState.Unchecked, view.Selection.CheckAt(0).State);
        Assert.Null(view.ScopeAt(0));
        Assert.True(next.Enabled);
        Assert.False(add.Enabled);
    }

    private static void SetIncrementalScope(ModernFormsTestHost host, PlaylistPreviewControl view, YtDlpSelectionIntent? policy)
    {
        var work = Task.CompletedTask;
        Ui(host, () => work = view.ApplyScopeAsync(policy, [], []));
        Pump(host, () => work.IsCompletedSuccessfully);
    }

    private static PlaylistMetadata IncrementalPlaylist(IReadOnlyList<PlaylistEntry> entries) =>
        new("fixture", "Playlist", null, "https://example.test/playlist", null, entries);

    private sealed class CountedPlaylist(int count) : IReadOnlyList<PlaylistEntry>
    {
        private readonly PlaylistEntry[] rows = Enumerable.Range(1, count).Select(position =>
        {
            var id = $"mtd{position:D8}";
            return new PlaylistEntry(id, "Entry " + position, "https://www.youtube.com/watch?v=" + id, position,
                position == 9 ? null : position == 16 ? 20 : 100, "Band", null, "public", null)
                { Bytes = position % 3 == 0 ? null : position % 5 == 0 ? 50 : 200 };
        }).ToArray();
        private int reads;
        public int Count => rows.Length;
        public int Reads => Volatile.Read(ref reads);
        public void Reset() => Interlocked.Exchange(ref reads, 0);
        public PlaylistEntry this[int index] { get { Interlocked.Increment(ref reads); return rows[index]; } }
        public IEnumerator<PlaylistEntry> GetEnumerator()
        {
            for (var index = 0; index < Count; index++) yield return this[index];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
