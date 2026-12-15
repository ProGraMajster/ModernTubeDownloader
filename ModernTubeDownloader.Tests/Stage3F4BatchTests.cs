using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    [Trait("Fixture", "Stage3F4Batch")]
    public async Task FourSessionManifestsMissingAcrossTwoRestartsLeaveFourPreparedSessionsAvailable()
    {
        var profile = AppPaths.Create(Path.Combine(root, "batch-startup"));
        var batchRoot = Path.Combine(profile.RootDirectory, "Batch");
        Guid[] healthy;
        using (var seed = BatchServices(profile))
        {
            healthy = new Guid[4];
            for (var index = 0; index < healthy.Length; index++)
                healthy[index] = (await seed.Batch.ImportTextAsync($"https://example.invalid/prepared-{index}")).Id;
            await seed.ShutdownAsync();
        }
        var missing = Enumerable.Range(1, 4).Select(_ => Guid.NewGuid()).ToArray();
        foreach (var id in missing) Directory.CreateDirectory(Folder(batchRoot, id));
        var readable = new BatchImportEntry { Url = "https://example.invalid/readable", Ordinal = 1 };
        await File.WriteAllTextAsync(Path.Combine(Folder(batchRoot, missing[0]), "entries.jsonl"), Line(readable) + "\n");
        var untouched = Hashes(batchRoot);

        for (var restart = 0; restart < 2; restart++)
        {
            Guid logSession;
            using (var services = BatchServices(profile))
            {
                logSession = services.Diagnostics.SessionId;
                Assert.Equal(4, services.Batch.LastRecoveryAttention);
                var sessions = await services.Batch.ScanRecoveryAsync(null, default);
                Assert.Equal(8, sessions.Count);
                Assert.Equal(healthy.Order(), sessions.Where(result => result.Actions.HasFlag(BatchRecoveryActions.Continue))
                    .Select(result => result.SessionId!.Value).Order());
                Assert.Equal(missing.Order(), sessions.Where(result => result.Reason == BatchRecoveryReason.MissingManifest)
                    .Select(result => result.SessionId!.Value).Order());
                Assert.All(sessions.Where(result => result.Reason == BatchRecoveryReason.MissingManifest),
                    result => Assert.False(result.Actions.HasFlag(BatchRecoveryActions.Repair)));
                foreach (var id in healthy)
                    Assert.Single((await services.Batch.OpenAsync(id)).Snapshot());
                var exportPath = Path.Combine(profile.RootDirectory, $"batch-export-{restart}.jsonl");
                var exported = await services.Batch.ExportRecoveryAsync(missing[0], exportPath);
                Assert.Equal(1, exported.ExportableRows);
                Assert.Equal(readable.Id, JsonSerializer.Deserialize<BatchImportEntry>(
                    Assert.Single(await File.ReadAllLinesAsync(exportPath)), JsonDefaults.Options)!.Id);
                Assert.Empty(services.Queue.Snapshot());
                if (restart == 0) VerifyBatchSummary(services, 4, 4);
                await services.ShutdownAsync();
            }
            var rows = await new DiagnosticLogReader(profile).PageAsync(new(Module: DiagnosticModule.Batch, Session: logSession), 0, 100, default);
            var summary = Assert.Single(rows.Events, row => row.Stage == DiagnosticStage.Recover && row.Counts is { Items: 4, Errors: 4 });
            var reason = Assert.Single(rows.Events, row => row.Reason == DiagnosticReason.BATCH_MANIFEST_MISSING);
            Assert.Equal(summary.OperationId, reason.OperationId);
            Assert.Equal(untouched, Hashes(batchRoot));
            Assert.Equal(8, Directory.GetDirectories(batchRoot).Length);
        }
    }

    [Fact]
    [Trait("Fixture", "Stage3F4Batch")]
    public async Task BatchRecoveryDistinguishesTerminalMarkersMalformedManifestDeniedDirectoryAndReadablePrefix()
    {
        var profile = AppPaths.Create(Path.Combine(root, "batch-separate-causes"));
        var batchRoot = Path.Combine(profile.RootDirectory, "Batch");
        using (var seed = BatchServices(profile))
        {
            await seed.Batch.ImportTextAsync("https://example.invalid/available");
            await seed.ShutdownAsync();
        }
        var cancelled = Guid.NewGuid();
        var rejected = Guid.NewGuid();
        var malformed = Guid.NewGuid();
        var denied = Guid.NewGuid();
        var partial = Guid.NewGuid();
        foreach (var id in new[] { cancelled, rejected, malformed, denied, partial }) Directory.CreateDirectory(Folder(batchRoot, id));
        foreach (var (id, outcome) in new[] { (cancelled, "Cancelled"), (rejected, "Rejected") })
            await AtomicJsonFile.WriteAsync(Path.Combine(Folder(batchRoot, id), "import-terminal.json"),
                new { SchemaVersion = 1, SessionId = id, Outcome = outcome, QueueAdmission = false, RecordedAt = DateTimeOffset.UtcNow });
        await File.WriteAllTextAsync(Path.Combine(Folder(batchRoot, malformed), "session.json"), "{bad");
        var row = new BatchImportEntry { Url = "https://example.invalid/prefix", Ordinal = 1 };
        await File.WriteAllTextAsync(Path.Combine(Folder(batchRoot, partial), "entries.tmp"), Line(row) + "\n{torn");
        var deniedFolder = new DirectoryInfo(Folder(batchRoot, denied));
        // Deny the fixture directory and inheritance to its manifest, then restore the ACL by exact path.
        await File.WriteAllTextAsync(Path.Combine(deniedFolder.FullName, "session.json"), "{denied");
        var hashes = Hashes(batchRoot);
        var acl = deniedFolder.GetAccessControl();
        using var user = WindowsIdentity.GetCurrent();
        var deny = new FileSystemAccessRule(user.User!, FileSystemRights.ReadData | FileSystemRights.ReadAttributes,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny);
        acl.AddAccessRule(deny);
        deniedFolder.SetAccessControl(acl);
        try
        {
            using var services = BatchServices(profile);
            Assert.Equal(3, services.Batch.LastRecoveryAttention);
            var found = (await services.Batch.ScanRecoveryAsync(null, default)).ToDictionary(result => result.SessionId!.Value);
            Assert.Equal(3, services.Batch.LastRecoveryAttention);
            foreach (var id in new[] { cancelled, rejected })
            {
                Assert.Equal(BatchRecoveryReason.TerminalImport, found[id].Reason);
                Assert.False(found[id].Actions.HasFlag(BatchRecoveryActions.Continue));
            }
            Assert.Equal(BatchRecoveryReason.ManifestJson, found[malformed].Reason);
            Assert.Equal(BatchRecoveryReason.AccessDenied, found[denied].Reason);
            Assert.Equal(BatchRecoveryReason.BaseRecord, found[partial].Reason);
            Assert.Equal(1, found[partial].ExportableRows);
            var destination = Path.Combine(profile.RootDirectory, "prefix.jsonl");
            await services.Batch.ExportRecoveryAsync(partial, destination);
            Assert.Equal(row.Id, JsonSerializer.Deserialize<BatchImportEntry>(
                Assert.Single(await File.ReadAllLinesAsync(destination)), JsonDefaults.Options)!.Id);
            Assert.Empty(services.Queue.Snapshot());
            VerifyBatchSummary(services, 1, 3);
            await services.ShutdownAsync();
        }
        finally
        {
            acl.RemoveAccessRuleSpecific(deny);
            deniedFolder.SetAccessControl(acl);
        }
        Assert.Equal(hashes, Hashes(batchRoot));
    }

    private static AppServices BatchServices(AppPaths paths) =>
        AppServices.Create(paths, new HttpClient(new QueueFixtureOffline()), deferWorkStart: true);

    private static string Folder(string batchRoot, Guid id) => Path.Combine(batchRoot, id.ToString("N"));
    private static string Line(BatchImportEntry row) => JsonSerializer.Serialize(row, new JsonSerializerOptions(JsonDefaults.Options) { WriteIndented = false });
    private static string[] Hashes(string directory) => Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(path => $"{Path.GetRelativePath(directory, path)}:{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}").ToArray();

    private static void VerifyBatchSummary(AppServices services, int healthy, int attention)
    {
        services.Localization.SetLanguage("en");
        using var host = ModernFormsTestHost.Create();
        using var owner = new Form();
        using var form = new BatchRecoveryForm(services);
        var parent = host.Show(owner, 1000, 720);
        var dialog = host.ShowDialog(form, parent, new TestViewport(840, 518));
        var summary = Assert.Single(form.Controls.OfType<Panel>().Single().Controls.OfType<Label>(),
            label => label.AccessibleAutomationId == "BatchRecoverySummary");
        var deadline = Stopwatch.StartNew();
        while (string.IsNullOrEmpty(summary.Text) && deadline.Elapsed < TimeSpan.FromSeconds(8))
        {
            host.ProcessPendingWork();
            Thread.Sleep(5);
        }
        Assert.Equal(services.Localization.Get("Batch.Recovery.Summary", healthy, attention), summary.Text);
        form.Close();
        host.ProcessPendingWork();
        Assert.True(dialog.IsClosed);
        host.Dispatcher.ThrowUnhandledExceptions();
    }
}
