using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernFormsNext.WindowKit.Platform.Storage.FileIO;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Fact]
    public async Task HistoryLocationAuditKeepsMissingStatusAndShowsUnconfirmedCandidatesWithoutWrites()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        var root = services.Paths.RootDirectory;
        var present = Path.Combine(root, "present.mp4");
        var missing = Path.Combine(root, "original", "same.mp4");
        var candidateRoot = Path.Combine(root, "search");
        var candidate = Path.Combine(candidateRoot, "same.mp4");
        var nested = Path.Combine(candidateRoot, "nested");
        Directory.CreateDirectory(nested);
        await File.WriteAllBytesAsync(present, [1, 2, 3]);
        await File.WriteAllBytesAsync(candidate, [1, 2, 3]); // Matching name and size remain unconfirmed.
        await File.WriteAllBytesAsync(Path.Combine(nested, "same.mp4"), [4, 5]);
        DownloadHistoryEntry[] rows = [TestRow(present), TestRow(missing)];
        foreach (var row in rows) await services.History.AddAsync(row);
        var before = await File.ReadAllBytesAsync(services.Paths.HistoryFile);
        var audit = HistoryLocationAudit.Run(rows, [candidateRoot], null, default);
        Assert.False(audit.SearchIncomplete);
        Assert.Equal(HistoryLocationStatus.Present, audit.Rows[0].Status);
        Assert.Equal(HistoryLocationStatus.Missing, audit.Rows[1].Status);
        Assert.Equal(2, audit.Rows[1].Candidates.Count);
        Assert.Contains(audit.Rows[1].Candidates, entry => entry.Path == candidate && entry.MatchesRecordedSize == true);
        Assert.Contains(audit.Rows[1].Candidates, entry => entry.MatchesRecordedSize == false);
        Assert.Equal(before, await File.ReadAllBytesAsync(services.Paths.HistoryFile));
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(candidate));
        Assert.False(File.Exists(missing));
        Assert.True(HistoryLocationAudit.Run(rows, [Path.Combine(root, "offline-search")], null, default).SearchIncomplete);
        await services.ShutdownAsync();
    }

    [Fact]
    public void KnownWrongSizesCannotCrowdOutEligibleCandidates()
    {
        using var fixture = new Fixture();
        var root = fixture.Root;
        var search = Path.Combine(root, "search");
        var right = Path.Combine(search, "right");
        for (var index = 0; index < 7; index++)
        {
            var other = Path.Combine(search, "other" + index);
            Directory.CreateDirectory(other);
            File.WriteAllBytes(Path.Combine(other, "same.mp4"), [1]);
        }
        Directory.CreateDirectory(right);
        var winner = Path.Combine(right, "same.mp4");
        File.WriteAllBytes(winner, [1, 2, 3]);
        var row = TestRow(Path.Combine(root, "missing", "same.mp4"));
        var result = HistoryLocationAudit.Run([row], [search], null, default);
        Assert.False(result.SearchIncomplete);
        Assert.Equal(winner, Assert.Single(result.Rows[0].Candidates, candidate => candidate.MatchesRecordedSize == true).Path);

        Assert.True(HistoryLocationAudit.Run([row with { FileSizeBytes = 1 }], [search], null, default).SearchIncomplete);
        Assert.True(HistoryLocationAudit.Run([row with { FileSizeBytes = null }], [search], null, default).SearchIncomplete);
    }

    [Fact]
    public void HistoryLocationAuditReadsTenThousandAddressesWithCancellableScope()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(fixture.Root);
        var file = Path.Combine(fixture.Root, "synthetic.mp4");
        File.WriteAllBytes(file, [1, 2, 3]);
        var sample = TestRow(file);
        var rows = Enumerable.Range(0, HistoryLocationAudit.MaximumRecords)
            .Select(_ => sample with { QueueItemId = Guid.NewGuid() }).ToArray();
        var report = HistoryLocationAudit.Run(rows, [], null, default);
        Assert.Equal(rows.Length, report.Rows.Count);
        Assert.All(report.Rows, row => Assert.Equal(HistoryLocationStatus.Present, row.Status));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => HistoryLocationAudit.Run(rows, [], null, cancellation.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryLocationAuditRendersInBothShells(bool modern)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        var evidence = Environment.GetEnvironmentVariable("MTD_STAGE6B_EVIDENCE");
        var root = string.IsNullOrEmpty(evidence) ? services.Paths.RootDirectory
            : Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "MTD-History-" + Guid.NewGuid().ToString("N"))).FullName;
        var sample = TestRow(Path.Combine(root, "Archive", "interview.mp4")) with { Title = "Interview archive" };
        var search = Directory.CreateDirectory(Path.Combine(root, "Candidates"));
        await File.WriteAllBytesAsync(Path.Combine(root, "existing.mp4"), [1, 2, 3]);
        await File.WriteAllBytesAsync(Path.Combine(search.FullName, "interview.mp4"), [1, 2, 3]);
        var existing = TestRow(Path.Combine(root, "existing.mp4")) with { Title = "Studio session" };
        var missing = TestRow(Path.Combine(root, "field.mp4")) with { Title = "Field recording" };
        DownloadHistoryEntry[] entries = [sample, existing, missing];
        foreach (var row in entries) await services.History.AddAsync(row);
        try
        {
            using (var host = ModernFormsTestHost.Create())
            {
                services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
                services.Appearance.Initialize();
                using var owner = new Form();
                using var history = new HistoryView(services, modern) { Visible = false };
                owner.Controls.Add(history);
                var parent = host.Show(owner, 1280, 900);
                Ui(host, () => history.Visible = true);
                Pump(host, () => Find<Button>(history, "HistoryAuditLocations").Enabled);
                using var form = new HistoryLocationAuditForm(services, null, entries, entries);
                var modal = host.ShowDialog(form, parent, new TestViewport(950, 720));
                var surface = form.Controls.OfType<Panel>().Single();
                host.Services.Storage.Folders = [new BclStorageFolder(search)];
                Click(host, surface, "HistoryAuditAddRoot");
                Pump(host, () => Find<ComboBox>(surface, "HistoryAuditRoots").Items.Count == 1);
                Click(host, surface, "HistoryAuditStart");
                Pump(host, () => Find<DataGridView>(surface, "HistoryAuditResults").Rows.Count == 3);
                Assert.Contains(services.Localization["MediaVerification.FileMissing"], Find<TextBox>(surface, "HistoryAuditDetails").Text);
                Assert.Contains("interview.mp4", Find<TextBox>(surface, "HistoryAuditDetails").Text);
                if (!string.IsNullOrEmpty(evidence))
                {
                    Directory.CreateDirectory(evidence);
                    using var capture = modal.CaptureRenderedSnapshot();
                    File.WriteAllBytes(Path.Combine(evidence, modern ? "history-modern.png" : "history-classic.png"), capture.EncodePng());
                }
                Ui(host, form.Close);
                Pump(host, () => modal.IsClosed);
                host.Dispatcher.ThrowUnhandledExceptions();
            }
        }
        finally
        {
            if (!string.IsNullOrEmpty(evidence)) Directory.Delete(root, true);
        }
        await services.ShutdownAsync();
    }
}
