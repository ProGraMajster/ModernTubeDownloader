using System.Text.Json;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueueFailureDiagnosticsStartsAtTheFailedOperationAndLimitsExport(bool modern)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Appearance.Profile.InterfaceMode = modern ? AppInterfaceMode.ModernDashboard : AppInterfaceMode.Classic;
        var item = new DownloadQueueItem
        {
            Status = DownloadStatus.Failed, FailureCategory = nameof(DownloadFailureCategory.RateLimited), FailureHttpStatus = 429,
            AttemptCount = 2, MaximumAttempts = 3, CompletedAt = DateTimeOffset.UtcNow
        };
        var session = Guid.NewGuid();
        await File.WriteAllLinesAsync(Path.Combine(services.Paths.LogDirectory, $"MTD-events-v1-{DateTime.UtcNow:yyyyMMdd}-{session:N}-000001.log"),
            [Entry(item.Id, null, DiagnosticModule.Downloads), Entry(Guid.NewGuid(), item.Id, DiagnosticModule.Tools),
                Entry(Guid.NewGuid(), null, DiagnosticModule.Organizer)]);

        using (var host = ModernFormsTestHost.Create())
        {
            services.Appearance.Initialize();
            using var owner = new Form();
            var parent = host.Show(owner, 1120, 890);
            using var form = new DiagnosticsCenterForm(services, QueueFailureContext.From(item));
            var modal = host.ShowDialog(form, parent, new TestViewport(1120, 890));
            var surface = Root(form);
            Assert.Equal(services.Localization["Error.Download.RateLimited"], Find<Label>(surface, "DiagnosticsCenterFailureReason").Text);
            Assert.Contains(item.Id.ToString("D"), Find<Label>(surface, "DiagnosticsCenterFailureFacts").Text);
            Click(host, surface, "DiagnosticsCenterFailureLogs");
            var results = Find<ListBox>(surface, "DiagnosticsCenterResults");
            Pump(host, () => results.Items.Count == 2);
            Assert.DoesNotContain(results.Items.Cast<object>(), row => row.ToString()!.Contains("Organizer", StringComparison.Ordinal));

            Click(host, surface, "DiagnosticsCenterTabOperations");
            Click(host, surface, "DiagnosticsCenterFailureExport");
            var scope = Find<ComboBox>(surface, "DiagnosticsCenterExportScope");
            Assert.False(scope.Enabled);
            Assert.Equal(services.Localization["Diagnostics.Center.SelectedFilters"], Assert.Single(scope.Items.Cast<object>()).ToString());
            Ui(host, form.Close);
            Pump(host, () => modal.IsClosed);
            Assert.Equal(DownloadStatus.Failed, item.Status);
        }
        await services.ShutdownAsync();

        string Entry(Guid id, Guid? parent, DiagnosticModule module) => JsonSerializer.Serialize(
            DiagnosticRecord.Create(new(module, DiagnosticStage.Run, DiagnosticOutcome.Failed,
                DiagnosticLevel.Error, id, parent), session, "1.4.0-dev.1"), DiagnosticRecord.Json);
    }

    [Fact]
    public async Task QueueFailureDiagnosticsLegacyEvidenceNeverOpensUnrelatedOperations()
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        const string privateText = "https://example.test?access_token=secret";
        var evidence = new FailureEvidence(DiagnosticModule.Live, DiagnosticStage.Run, Guid.Empty,
            MessageKey: privateText, HttpStatus: 600, Part: 2);
        Assert.Null(evidence.Correlation);
        Assert.DoesNotContain("secret", evidence.CopySummary());
        Assert.DoesNotContain("HTTP", evidence.CopySummary());
        Assert.Contains("Part 2", evidence.CopySummary());
        using (var host = ModernFormsTestHost.Create())
        {
            services.Appearance.Initialize();
            using var owner = new Form();
            var parent = host.Show(owner, 1120, 890);
            using var form = new DiagnosticsCenterForm(services, evidence);
            var modal = host.ShowDialog(form, parent, new TestViewport(1120, 890));
            var surface = Root(form);
            Assert.Contains(services.Localization["Diagnostics.Center.FailureUncorrelated"],
                Find<Label>(surface, "DiagnosticsCenterFailureFacts").Text);
            Assert.Equal(services.Localization["Diagnostics.Center.FailureUnknown"],
                Find<Label>(surface, "DiagnosticsCenterFailureReason").Text);
            Ui(host, form.Close);
            Pump(host, () => modal.IsClosed);
        }
        await services.ShutdownAsync();
    }

    [Fact]
    public void QueueFailureDiagnosticsDiscardsLegacyTextAndInvalidCategories()
    {
        var item = new DownloadQueueItem
        {
            Title = "private-title", SourceUrl = "https://example.test?access_token=secret",
            OutputDirectory = @"C:\Users\private-person", FailureMessageKey = "raw-cookie: private",
            ErrorMessage = "username=user\npassword=secret", FailureTechnicalSummary = "Authorization: Bearer private",
            FailureCategory = "401; private", FailureHttpStatus = 600, AttemptCount = 2, MaximumAttempts = 3
        };
        var context = QueueFailureContext.From(item);
        Assert.Equal(DownloadFailureCategory.Unknown, context.Category);
        Assert.Null(context.HttpStatus);
        Assert.Null(context.MessageKey);
        Assert.Equal($"VOD · Unknown{Environment.NewLine}OperationId {item.Id:D}{Environment.NewLine}Attempt 2/3", context.Evidence());

        item.FailureCategory = nameof(DownloadFailureCategory.Unsupported);
        item.FailureMessageKey = DownloadOptionCompatibilityValidator.MessageKey(DownloadOptionIssue.MarkRequiresMkv);
        context = QueueFailureContext.From(item);
        Assert.Equal(DownloadFailureCategory.Unsupported, context.Category);
        Assert.Equal(item.FailureMessageKey, context.MessageKey);
        Assert.DoesNotContain(item.FailureMessageKey, context.Evidence());
    }
}
