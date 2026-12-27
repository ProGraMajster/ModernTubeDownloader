using System.IO.Compression;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Authentication;
using ModernTubeDownloader.Batch;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Theming;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ExperiencePresentationTests
{
    private const string AnalysisUrl = "https://example.test/analysis-failure/";
    private const string AnalysisCanary = "MTD_DUMMY_CANARY_41217";
    private static readonly (string Route, DownloadFailureCategory Category)[] AnalysisFailures =
    [
        ("curly", DownloadFailureCategory.Authentication),
        ("straight", DownloadFailureCategory.Authentication),
        ("secret", DownloadFailureCategory.Authentication),
        ("cookies", DownloadFailureCategory.CookieUnavailable),
        ("suppressed", DownloadFailureCategory.Unknown),
        ("network", DownloadFailureCategory.Network),
        ("unavailable", DownloadFailureCategory.Unavailable),
        ("unknown", DownloadFailureCategory.Unknown)
    ];

    [Fact]
    public void AnalysisFailureTranslationsExplainVerificationAndPointToExistingSettings()
    {
        var text = new LocalizationService("en");
        const string key = "Error.Download.Authentication";
        Assert.Equal(16, text.AvailableLanguages.Count);
        foreach (var language in text.AvailableLanguages)
        {
            var resources = text.GetResources(language);
            Assert.False(string.IsNullOrWhiteSpace(resources[key]));
            Assert.DoesNotContain("--cookies", resources[key]);
            if (language is not ("en" or "pl")) continue;
            Assert.Contains(language == "pl" ? "weryfikacji" : "verification", resources[key]);
            Assert.Contains(resources["Nav.Settings"], resources[key]);
            Assert.Contains(resources["Settings.Cookies"], resources[key]);
        }
    }

    [Theory]
    [InlineData("pl", false)] [InlineData("en", false)]
    [InlineData("pl", true)] [InlineData("en", true)]
    public async Task AnalysisFailureShowsLocalizedFeedbackWithoutCredentialsOrRetries(string language, bool modern)
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        var logs = app.Paths.LogDirectory;
        try
        {
            Assert.Equal(AuthenticationSource.None, app.Authentication.Source);
            app.Localization.SetLanguage(language);
            foreach (var (route, category) in AnalysisFailures)
            {
                using var host = ModernFormsTestHost.Create();
                // Applying the theme synchronously requires a live dispatcher on this thread.
                app.Appearance.Initialize();
                var view = new DownloadsView(app); // The host disposes the view when closing the window.
                Task? work = null;
                Ui(host, () =>
                {
                    host.Show(view, 1450, 960);
                    AppTypography.SetDashboardPresentation(view, modern);
                    view.SetDashboard(modern);
                    work = view.AcceptDesktopUrlAsync(AnalysisUrl + route);
                });
                Pump(host, () => work!.IsCompleted);
                Assert.True(work!.IsCompletedSuccessfully);
                var expected = app.Localization["Error.Download." + category];
                Assert.Contains(Descendants(view).OfType<Label>(), label => label.Visible && label.Text == expected);
                Assert.DoesNotContain(Descendants(view), control => control.Text?.Contains(AnalysisCanary) == true);
                Assert.Empty(app.Queue.Snapshot());
                Assert.Empty(app.History.Snapshot());
            }

            var zip = Path.Combine(fixture.Root, "diagnostics.zip");
            await app.Diagnostics.ExportAsync(zip, true, default);
            using var archive = ZipFile.OpenRead(zip);
            var contents = archive.Entries.Select(entry =>
            {
                using var reader = new StreamReader(entry.Open());
                return reader.ReadToEnd();
            }).ToArray();
            Assert.DoesNotContain(contents, value => value.Contains(AnalysisCanary));
            Assert.Contains(contents, value => value.Contains("TOOL_AUTHENTICATION_REQUIRED"));
        }
        finally { await app.ShutdownAsync(); app.Dispose(); }

        var lines = Directory.GetFiles(logs, "*", SearchOption.AllDirectories).SelectMany(File.ReadLines).ToArray();
        Assert.DoesNotContain(lines, line => line.Contains(AnalysisCanary));
        Assert.Equal(AnalysisFailures.Length, lines.Count(line => line.Contains("Tools.Run.Failed")));
        Assert.Equal(3, lines.Count(line => line.Contains("Downloads.Metadata.Failed") &&
            line.Contains("TOOL_AUTHENTICATION_REQUIRED")));
    }

    [Fact]
    public async Task AnalysisFailurePreservesOnlySafeCategoryInExceptionAndBatch()
    {
        using var fixture = new Fixture();
        using var app = await fixture.Services(AppThemeMode.Dark);
        try
        {
            Assert.Equal(AuthenticationSource.None, app.Authentication.Source);
            var session = await app.Batch.ImportTextAsync(
                string.Join("\n", AnalysisFailures.Select(item => AnalysisUrl + item.Route)), workers: 1);
            await app.Batch.StartAsync(session);
            var rows = session.Snapshot();
            Assert.Equal(AnalysisFailures.Length, rows.Count);
            foreach (var (route, category) in AnalysisFailures)
            {
                var url = AnalysisUrl + route;
                var error = await Assert.ThrowsAsync<ExternalProcessException>(() => app.Metadata.AnalyzeLocalAsync(url));
                var failure = DownloadFailureClassifier.Classify(error);
                Assert.Equal(category, failure.Category);
                Assert.Equal(1, failure.ExitCode);
                Assert.NotNull(error.Result);
                Assert.Empty(error.Result.StandardOutputText);
                var diagnostic = Assert.Single(error.Result.StandardError);
                Assert.DoesNotContain(AnalysisCanary, error.ToString() + diagnostic + failure.TechnicalSummary);
                if (category is DownloadFailureCategory.Authentication or DownloadFailureCategory.CookieUnavailable || route == "suppressed")
                {
                    Assert.False(failure.Retryable);
                    Assert.Equal("<browser-cookie-diagnostic>", diagnostic);
                }

                var row = Assert.Single(rows, item => item.Url == url);
                Assert.Equal(category == DownloadFailureCategory.Authentication ? BatchEntryStatus.AuthRequired : BatchEntryStatus.Failed,
                    row.Status);
                Assert.Equal("Error.Download." + category, row.ErrorKey);
                Assert.Equal(category, row.FailureEvidence?.Category);
                Assert.DoesNotContain(AnalysisCanary, row.FailureEvidence!.CopySummary());
            }
            Assert.Empty(app.Queue.Snapshot());
            Assert.Empty(app.History.Snapshot());
        }
        finally { await app.ShutdownAsync(); }
    }
}
