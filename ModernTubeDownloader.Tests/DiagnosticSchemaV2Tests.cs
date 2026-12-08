using System.IO.Compression;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Tests;

public sealed class DiagnosticSchemaV2Tests
{
    [Fact]
    public void EventPartitionsHaveNoCollisionsAndKeepReleasedIds()
    {
        var ids = from module in Enum.GetValues<DiagnosticModule>()
                  from stage in Enum.GetValues<DiagnosticStage>()
                  from outcome in Enum.GetValues<DiagnosticOutcome>()
                  select DiagnosticRecord.Id(module, stage, outcome);
        Assert.Equal(ids.Count(), ids.Distinct().Count());
        Assert.Equal(231, DiagnosticRecord.Id(DiagnosticModule.Application, DiagnosticStage.Recover, DiagnosticOutcome.Denied));
        Assert.Equal(3189, DiagnosticRecord.Id(DiagnosticModule.Batch, DiagnosticStage.Match, DiagnosticOutcome.Failed));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiagnosticRecord.Id(DiagnosticModule.Application, (DiagnosticStage)64, DiagnosticOutcome.Requested));
    }

    [Fact]
    public void ExceptionChainRetainsOwnFrameIdentityWithoutUserMessages()
    {
        const string privateText = @"https://private.example/download?token=sentinel C:\Users\private\filename cookies=secret";
        var inner = Assert.Throws<IOException>(() => OrganizerPathSafety.LocalPath(privateText));
        var error = new AggregateException(privateText, new InvalidOperationException(privateText, inner), new UnauthorizedAccessException(privateText));
        var record = DiagnosticRecord.Create(new(DiagnosticModule.Organizer, DiagnosticStage.Validate,
            DiagnosticOutcome.Failed, DiagnosticLevel.Error, Exception: error)
            { Reason = DiagnosticReason.ORGANIZER_SOURCE_DRIVE_UNAVAILABLE }, Guid.NewGuid(), "1.4.1", sequence: 12);
        var json = JsonSerializer.Serialize(record, DiagnosticRecord.Json);
        Assert.DoesNotContain("private", json);
        Assert.DoesNotContain("cookies", json);
        var read = Assert.IsType<DiagnosticRecord>(DiagnosticRecord.ReadForExport(json));
        Assert.Equal(2, read.SchemaVersion);
        Assert.Equal(12, read.Sequence);
        Assert.Equal(DiagnosticReason.ORGANIZER_SOURCE_DRIVE_UNAVAILABLE, read.Reason);
        Assert.Equal(typeof(DiagnosticRecord).Module.ModuleVersionId, read.BuildId);
        Assert.Collection(read.Exceptions!,
            row => { Assert.Equal(DiagnosticError.Aggregate, row.Type); Assert.Null(row.Parent); },
            row => { Assert.Equal(DiagnosticError.InvalidOperation, row.Type); Assert.Equal(0, row.Parent); },
            row =>
            {
                Assert.Equal(DiagnosticError.IO, row.Type);
                Assert.Equal(1, row.Parent);
                Assert.Contains(row.Frames!, frame => typeof(DiagnosticRecord).Module.ResolveMethod(frame.MethodToken)?.Name == "LocalPath");
            },
            row => { Assert.Equal(DiagnosticError.AccessDenied, row.Type); Assert.Equal(0, row.Parent); });
    }

    [Fact]
    public void V1AndSpoofedV2TextAreSanitized()
    {
        var row = DiagnosticRecord.Create(new(DiagnosticModule.Application, DiagnosticStage.Recover, DiagnosticOutcome.Denied),
            Guid.NewGuid(), "1.4.0") with { CallSite = "private", SourceCommit = "secret", Reason = (DiagnosticReason)999 };
        var read = DiagnosticRecord.ReadForExport(JsonSerializer.Serialize(row, DiagnosticRecord.Json))!;
        Assert.Null(read.CallSite);
        Assert.Null(read.SourceCommit);
        Assert.Null(read.Reason);
        Assert.NotNull(read.BuildId);
        var v1 = DiagnosticRecord.ReadForExport(JsonSerializer.Serialize(row with { SchemaVersion = 1 }, DiagnosticRecord.Json))!;
        Assert.Equal(1, v1.SchemaVersion);
        Assert.Null(v1.BuildId);
        Assert.Equal(231, v1.EventId);
    }

    [Fact]
    public void SupportModeScopeAndExpiryKeepOriginalLogLevelAndPreserveLimitedBreadcrumbs()
    {
        using var sandbox = new Scratch();
        var time = new Clock();
        using (var logger = new FileAppLogger(sandbox.Root, new(), time))
        {
            logger.SetDetail(true, false);
            logger.SetSupport(DiagnosticModule.Batch, TimeSpan.FromMinutes(15));
            logger.Event(Marker(DiagnosticModule.Batch, DiagnosticLevel.Trace, 1));
            logger.Event(Marker(DiagnosticModule.Organizer, DiagnosticLevel.Trace, 2));
            time.Tick += TimeSpan.FromMinutes(15).Ticks;
            logger.EndExpiredSupport();
            Assert.Null(logger.Support);
            Assert.True(logger.IsEnabled(DiagnosticLevel.Debug));
            logger.Event(Marker(DiagnosticModule.Batch, DiagnosticLevel.Trace, 3));
            logger.SetDetail(false, false);
            for (var i = 0; i < 80; i++)
                logger.Event(Marker(DiagnosticModule.Application, DiagnosticLevel.Debug, 100 + i));
            logger.Event(Marker(DiagnosticModule.Application, DiagnosticLevel.Error, 200));
        }
        var rows = DiagnosticLogFiles.List(sandbox.Root).SelectMany(file => File.ReadLines(file.FullName))
            .Select(line => DiagnosticRecord.ReadForExport(line)!).ToArray();
        Assert.Equal(rows.Length, rows.Select(row => row.Sequence).Distinct().Count());
        Assert.All(rows, row => Assert.Equal(2, row.SchemaVersion));
        Assert.Equal(new long?[] { 1 }, rows.Where(row => row.LogLevel == DiagnosticLevel.Trace).Select(row => row.Counts?.Items));
        Assert.Equal(Enumerable.Range(116, 64).Select(value => (long?)value),
            rows.Where(row => row.LogLevel == DiagnosticLevel.Debug).Select(row => row.Counts?.Items).Order());
        Assert.Contains(rows, row => row is { Stage: DiagnosticStage.Support, Outcome: DiagnosticOutcome.Completed });

        static DiagnosticEvent Marker(DiagnosticModule module, DiagnosticLevel level, int value) =>
            new(module, DiagnosticStage.Presentation, DiagnosticOutcome.Completed, level, Counts: new(Items: value));
    }

    [Fact]
    public async Task BundleReviewUsesOnlyBoundedSanitizedEventEvidence()
    {
        using var sandbox = new Scratch();
        var file = Path.Combine(sandbox.Root, "support.zip");
        var row = DiagnosticRecord.Create(new(DiagnosticModule.Batch, DiagnosticStage.Recover, DiagnosticOutcome.Failed, DiagnosticLevel.Warn,
            Guid.NewGuid()) { Reason = DiagnosticReason.BATCH_MANIFEST_MISSING }, Guid.NewGuid(), "1.4.1") with { CallSite = "SECRET_MARKER" };
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            Add(zip, "manifest.json", """{"schemaVersion":2}""");
            Add(zip, "diagnostic-report.md", "SECRET_MARKER");
            Add(zip, "logs/events-000.jsonl", JsonSerializer.Serialize(row, DiagnosticRecord.Json) + "\n{\ntruncated");
        }
        var report = await DiagnosticSupportBundle.ReviewAsync(file, default);
        Assert.Contains("BATCH_MANIFEST_MISSING", report);
        Assert.Contains("Malformed records **1**, incomplete tails **1**", report);
        Assert.DoesNotContain("SECRET_MARKER", report);
    }

    [Theory]
    [InlineData("../out.json", false)]
    [InlineData("logs/../../out.json", false)]
    [InlineData("C:/out.json", false)]
    [InlineData("MANIFEST.JSON", false)]
    [InlineData("logs/events-012.jsonl", true)]
    public async Task BundleReviewRejectsUnsafeNamesDuplicatesAndOversizedPayloads(string entry, bool oversized)
    {
        using var sandbox = new Scratch();
        var file = Path.Combine(sandbox.Root, "support.zip");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            Add(zip, "manifest.json", """{"schemaVersion":1}""");
            using var stream = zip.CreateEntry(entry).Open();
            if (oversized)
            {
                var block = new byte[65536];
                for (var i = 0; i < 417; i++) stream.Write(block);
            }
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => DiagnosticSupportBundle.ReviewAsync(file, default));
    }

    [Fact]
    public async Task BundleReviewAcceptsReleasedWindowsExportsWithCarriageReturnExpansion()
    {
        using var sandbox = new Scratch();
        var file = Path.Combine(sandbox.Root, "support.zip");
        var row = DiagnosticRecord.Create(new(DiagnosticModule.Application, DiagnosticStage.Startup, DiagnosticOutcome.Completed),
            Guid.NewGuid(), "1.4.0") with { SchemaVersion = 1 };
        var line = JsonSerializer.Serialize(row, DiagnosticRecord.Json).PadRight(7999) + "\r\n";
        const int lines = 3277;
        Assert.True(line.Length * lines > new DiagnosticLogLimits().FileBytes);
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            Add(zip, "manifest.json", """{"schemaVersion":1}""");
            using var log = new StreamWriter(zip.CreateEntry("logs/events-000.jsonl").Open());
            for (var index = 0; index < lines; index++) log.Write(line);
        }
        var report = await DiagnosticSupportBundle.ReviewAsync(file, default);
        Assert.Contains("Accepted events **3277**. Event schemas **1**.", report);
    }

    [Fact]
    public async Task LocalProcessStartFailureStoresNoExecutablePathOrArguments()
    {
        using var sandbox = new Scratch();
        const string secret = "local-secret-sentinel";
        using (var logger = new FileAppLogger(sandbox.Root))
            await Assert.ThrowsAsync<ExternalProcessException>(() => new AsyncProcessRunner(logger)
                .RunAsync(new(Path.Combine(sandbox.Root, secret + ".exe"), ["--cookies", secret, "https://private.invalid/" + secret])));
        var log = File.ReadAllText(Assert.Single(DiagnosticLogFiles.List(sandbox.Root)).FullName);
        Assert.DoesNotContain(secret, log);
        Assert.DoesNotContain(sandbox.Root, log);
        Assert.Contains("TOOL_PROCESS_START_FAILED", log);
    }

    private static void Add(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(text);
    }

    private sealed class Clock : TimeProvider
    {
        internal long Tick;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Tick;
    }

    private sealed class Scratch : IDisposable
    {
        internal string Root { get; } = Directory.CreateTempSubdirectory("mtd-diagnostics-v2-").FullName;
        public void Dispose() => Directory.Delete(Root, true);
    }
}
