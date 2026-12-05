using System.Diagnostics;
using ModernFormsNext;
using ModernFormsNext.Testing;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Settings;
using ModernTubeDownloader.Updates;
using ModernTubeDownloader.Views;
using Path = System.IO.Path;

namespace ModernTubeDownloader.Tests;

public sealed partial class ApplicationUpdateTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartupUpdateChoicePersistsTheShownVersionWithoutChangingOptIn(bool skip)
    {
        using var fixture = new Fixture();
        using var http = new HttpClient();
        var paths = AppPaths.Create(Path.Combine(fixture.Root, "data"));
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync();
        settings.Current.Updates.Mode = UpdateInstallMode.NotifyOnly;
        var source = new CountingReleaseSource(Release());
        using var service = new ApplicationUpdateService(paths, settings, http, new NullAppLogger(), source, "1.1.0");
        using var startup = new StartupCoordinator(service, new NullAppLogger(), Guid.NewGuid());
        var outcome = await startup.PrepareAsync(false, _ => Task.FromResult(false), () => false, (offer, _) =>
        {
            Assert.Equal("1.2.0", offer.Version);
            Assert.True(offer.CanInstall);
            return Task.FromResult(skip ? StartupUpdateChoice.Skip : StartupUpdateChoice.Later);
        });
        Assert.Equal(StartupUpdateOutcome.Deferred, outcome);
        Assert.Equal(1, source.Calls);
        Assert.Null(startup.AcceptedVersion);
        Assert.False(settings.Current.Updates.InstallAtStartup);
        Assert.Equal(UpdateInstallMode.NotifyOnly, settings.Current.Updates.Mode);
        Assert.False(service.InstallationPending);
        using var restored = new ApplicationUpdateService(paths, settings, http, new NullAppLogger(), source, "1.1.0");
        await restored.InitializeAsync();
        Assert.Equal(skip ? "1.2.0" : null, restored.State.SkippedVersion);
        Assert.True(restored.State.RemindAfter > DateTimeOffset.UtcNow);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartupUpdateChoiceStagesOnlyExplicitVersionWithoutASecondReleaseCheck(bool workArrives)
    {
        using var fixture = new Fixture();
        var bytes = await File.ReadAllBytesAsync(fixture.Zip(("ModernTubeDownloader.exe", "synthetic")));
        using var transfer = new CountingDownloadHandler(bytes);
        using var http = new HttpClient(transfer);
        var paths = AppPaths.Create(Path.Combine(fixture.Root, "data"));
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync();
        settings.Current.Updates.Mode = UpdateInstallMode.NotifyOnly;
        var source = new CountingReleaseSource(Release());
        using var service = new ApplicationUpdateService(paths, settings, http, new NullAppLogger(), source, "1.1.0");
        using var startup = new StartupCoordinator(service, new NullAppLogger(), Guid.NewGuid());
        var pending = false;
        var outcome = await startup.PrepareAsync(false, _ => Task.FromResult(pending), () => false, (offer, _) =>
        {
            Assert.True(offer.CanInstall);
            pending = workArrives;
            return Task.FromResult(StartupUpdateChoice.UpdateNow);
        });
        Assert.Equal(workArrives ? StartupUpdateOutcome.Deferred : StartupUpdateOutcome.Ready, outcome);
        Assert.Equal(1, source.Calls);
        Assert.Equal(workArrives ? 0 : 2, transfer.Calls);
        Assert.False(service.CanInstallAtStartup);
        Assert.Equal(!workArrives, service.CanInstallStartupVersion(startup.AcceptedVersion));
        Assert.False(service.InstallationPending);
        if (workArrives) return;

        service.State.Available = Release("1.3.0");
        var invoked = false;
        service.InstallerProcessFactory = _ => { invoked = true; throw new InvalidOperationException(); };
        Assert.False(await service.DeferVersionAsync(true, "1.2.0", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.LaunchStartupInstallerAsync(() => true,
            () => Assert.Fail("The stale choice must not admit shutdown."), acceptedStartupVersion: startup.AcceptedVersion));
        Assert.False(invoked);
        Assert.Null(service.State.SkippedVersion);
        Assert.False(service.State.InstallationFailed);
        Assert.Null(service.State.LastStartupAttemptVersion);
    }

    [Fact]
    public async Task StartupUpdateChoiceUsesTheNormalGuardedRequestWithoutSavingOptIn()
    {
        using var fixture = new Fixture();
        var bytes = await File.ReadAllBytesAsync(fixture.Zip(("ModernTubeDownloader.exe", "synthetic")));
        using var http = new HttpClient(new CountingDownloadHandler(bytes));
        var paths = AppPaths.Create(Path.Combine(fixture.Root, "data"));
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync();
        using var service = new ApplicationUpdateService(paths, settings, http, new NullAppLogger(), new Source(Release()), "1.1.0");
        await service.CheckAsync();
        Assert.Equal(StartupUpdateOutcome.Ready, await service.PrepareStartupAsync(true, () => false, acceptedVersion: "1.2.0"));
        service.InstallerSourceDirectory = Directory.CreateDirectory(Path.Combine(fixture.Root, "synthetic-updater")).FullName;
        var committed = false;
        Process? witness = null;
        service.InstallerProcessFactory = request =>
        {
            var start = new ProcessStartInfo(CoreTests.FakeToolPath()) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("--sleep");
            var child = Process.Start(start) ?? throw new IOException("Synthetic child did not start.");
            witness = Process.GetProcessById(child.Id);
            _ = witness.Handle;
            return child;
        };
        try
        {
            await service.LaunchStartupInstallerAsync(() => true, () => committed = true, acceptedStartupVersion: "1.2.0");
            Assert.True(committed);
            Assert.True(service.InstallationPending);
            Assert.True(File.Exists(StartupUpdateAdmission.MarkerPath(service.State.LastInstallerRequest!)));
            Assert.Equal("1.2.0", service.State.LastStartupAttemptVersion);
            Assert.False(settings.Current.Updates.InstallAtStartup);
        }
        finally
        {
            if (witness is not null)
            {
                using (witness)
                {
                    if (!witness.HasExited) { witness.Kill(); await witness.WaitForExitAsync(); }
                }
            }
        }
    }

    [Fact]
    public async Task StartupUpdateChoiceBypassesPromptForCurrentVersion()
    {
        using var fixture = new Fixture();
        using var http = new HttpClient();
        var paths = AppPaths.Create(Path.Combine(fixture.Root, "data"));
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync();
        using var service = new ApplicationUpdateService(paths, settings, http, new NullAppLogger(), new Source(null), "1.1.0");
        using var startup = new StartupCoordinator(service, new NullAppLogger(), Guid.NewGuid());
        var outcome = await startup.PrepareAsync(false, _ => throw new InvalidOperationException(),
            () => false, (_, _) => throw new InvalidOperationException("The update offer was invoked for the current version."));
        Assert.Equal(StartupUpdateOutcome.Current, outcome);
    }
}

public sealed partial class ExperiencePresentationTests
{
    [Theory]
    [InlineData("en", 80, true)]
    [InlineData("pl", 100, true)]
    [InlineData("fr-FR", 150, false)]
    [InlineData("de-DE", 200, false)]
    public async Task StartupUpdateChoiceShowsVersionAndOnlyEnablesEligibleInstall(string language, int scale, bool canInstall)
    {
        using var fixture = new Fixture();
        using var services = await fixture.Services(AppThemeMode.Dark);
        services.Localization.SetLanguage(language);
        using (var host = ModernFormsTestHost.Create())
        {
            services.Appearance.Initialize();
            Theming.AppTypography.SetScale(scale);
            using var startup = new StartupCoordinator(services.Updates, services.Logger, Guid.NewGuid());
            using var form = new StartupUpdateForm(services, startup);
            var window = host.Show(form, 510, 355);
            Task<StartupUpdateChoice>? decision = null;
            Ui(host, () => decision = form.ChooseUpdateAsync(new("99.1.0", canInstall), default));
            var root = Root(form);
            Assert.Contains(Descendants(root).OfType<Label>(), label => label.Text.Contains("99.1.0", StringComparison.Ordinal));
            var install = Find<Button>(root, "StartupUpdateInstallNow");
            var skip = Find<Button>(root, "StartupUpdateSkip");
            Assert.Equal(canInstall, install.Enabled);
            Assert.True(install.Visible && skip.Visible && skip.Enabled);
            Assert.True(skip.Right <= root.Width);
            Assert.True(skip.Parent!.Top + skip.Bottom <= root.Height);
            Assert.True(Find<Button>(root, "StartupUpdateContinue").Enabled);
            if (Environment.GetEnvironmentVariable("MTD_STAGE6B_EVIDENCE") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                using var capture = window.CaptureRenderedSnapshot();
                File.WriteAllBytes(Path.Combine(directory, $"startup-{language}-{scale}.png"), capture.EncodePng());
            }
            Click(host, root, canInstall ? "StartupUpdateInstallNow" : "StartupUpdateSkip");
            Pump(host, () => decision!.IsCompleted);
            Assert.Equal(canInstall ? StartupUpdateChoice.UpdateNow : StartupUpdateChoice.Skip, await decision!);
            Ui(host, form.Finish);
            Pump(host, () => window.IsClosed);
        }
        await services.ShutdownAsync();
    }
}
