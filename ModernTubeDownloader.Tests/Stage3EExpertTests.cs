using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    [Trait("Fixture", "Stage3EExpert")]
    public async Task ExpertConfigReviewExpandsRelativeConfigAndBoundAliasInOrder()
    {
        Directory.CreateDirectory(root);
        var configPath = Path.Combine(root, "first.conf");
        var nestedPath = Path.Combine(root, "child.conf");
        await File.WriteAllTextAsync(nestedPath, "# Comment\n--alias --mtd-quiet --quiet\n--mtd-quiet");
        await File.WriteAllTextAsync(configPath, "--config-locations=child.conf\n--no-quiet");
        var plan = await YtDlpExpertConfiguration.PrepareAsync(configPath, "-F -- https://example.invalid/media.mp4", default);
        Assert.Equal(["first.conf", "child.conf"], plan.Files.Select(file => file.Name));
        Assert.All(plan.Files, file => Assert.Equal(64, file.Sha256.Length));
        Assert.Equal(["--quiet", "--no-quiet", "--list-formats", "--", "https://example.invalid/media.mp4"], plan.Command.Arguments.TakeLast(5));
        Assert.DoesNotContain(plan.Command.Arguments, argument => argument is "--alias" or "--config-locations");
        await plan.VerifyAsync(default);
        await File.WriteAllTextAsync(nestedPath, "--quiet");
        var changed = await Assert.ThrowsAsync<InvalidOperationException>(() => plan.VerifyAsync(default));
        Assert.Equal("Expert.ConfigChanged", changed.Message);
        Assert.Contains("--no-quiet", plan.Command.Arguments);
    }

    [Theory]
    [InlineData("--config-locations first.conf")]
    [InlineData("--config-locations ../extra.conf")]
    [InlineData("--config-locations C:\\extra.conf")]
    [InlineData("--alias --mtd-loop --mtd-loop")]
    [InlineData("--alias --mtd-hidden '--exec bad'")]
    [InlineData("--alias --mtd-unbound '--print {0}'")]
    [InlineData("--preset-alias mp3")]
    [InlineData("--compat-options all")]
    [InlineData("--no-check-certificates")]
    [InlineData("--unknown-option")]
    [Trait("Fixture", "Stage3EExpert")]
    public async Task ExpertConfigRejectsEffectsOutsideTheReviewedGrammar(string content)
    {
        Directory.CreateDirectory(root);
        var config = Path.Combine(root, "first.conf");
        await File.WriteAllTextAsync(config, content);
        var rejected = await Record.ExceptionAsync(() => YtDlpExpertConfiguration.PrepareAsync(config, "--help", default));
        Assert.True(rejected is ArgumentException or IOException, rejected?.ToString());
    }

    private sealed class AuthorizedSourceTheoryAttribute : TheoryAttribute
    {
        public AuthorizedSourceTheoryAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MTD_STAGE3E_YOUTUBE")) ||
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MTD_STAGE3E_EXPERT")))
                Skip = "Both runtime variants require an authorized source and a private evidence directory.";
        }
    }

    [AuthorizedSourceTheory]
    [InlineData("2026.12.06", "MTD_STAGE3D_OLD")]
    [InlineData("2026.12.12", "MTD_STAGE3D_NEW")]
    [Trait("Fixture", "Stage3EExpertLive")]
    public async Task ExpertUsesOwnedDenoForAuthorizedSource(string version, string executableEnv)
    {
        var source = OptInFactAttribute.Require("MTD_STAGE3E_YOUTUBE");
        var evidence = OptInFactAttribute.Require("MTD_STAGE3E_EXPERT");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        var token = limit.Token;
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        paths.EnsureCreated();
        var folder = Directory.CreateDirectory(Path.Combine(ToolPackageInstaller.VersionsDirectory(paths, ExternalToolKind.Deno), "approved-fixture")).FullName;
        var binary = Path.Combine(folder, "deno.exe");
        File.Copy(Assert.IsType<string>(Environment.GetEnvironmentVariable("MTD_STAGE3A_DENO")), binary);
        var installation = new ToolInstallationState { ExecutableRelativePath = Path.GetRelativePath(paths.ToolsDirectory, binary) };
        var ownership = await ToolPackageOwnership.CaptureAsync(folder, token);
        var state = new ToolManagerState { Deno = installation };
        state.ManagedVersions.Add(Path.GetRelativePath(paths.ToolsDirectory, folder), new(ExternalToolKind.Deno, installation, ownership));
        await AtomicJsonFile.WriteAsync(paths.ToolStateFile, state, token);
        var settings = new SettingsService(paths, new NullAppLogger());
        await settings.LoadAsync(token);
        settings.Current.UseCustomYtDlp = settings.Current.UseCustomFfmpeg = true;
        settings.Current.CustomYtDlpPath = Assert.IsType<string>(Environment.GetEnvironmentVariable(executableEnv));
        settings.Current.CustomFfmpegPath = Environment.GetEnvironmentVariable("MTD_STAGE3A_FFMPEG");
        settings.Current.CustomFfprobePath = Environment.GetEnvironmentVariable("MTD_STAGE3A_FFPROBE");
        await settings.SaveAsync(token);
        using var services = AppServices.Create(paths);
        await services.Tools.Initialization.WaitAsync(token);
        await using (var verified = await services.Tools.AcquireOwnedDenoAsync(token)) Assert.Equal(binary, verified.ExecutablePath);
        try
        {
            var result = await new YtDlpExpertService(paths, services.Tools)
                .RunAsync($"-v -F -- {source}", version, null, token, enableDeno: true);
            var trace = result.Process.StandardError;
            var denoSeen = trace.Any(line => line.Contains("JS runtimes: deno", StringComparison.OrdinalIgnoreCase));
            var provider = trace.Any(line => line.Contains("Solving JS challenges using deno", StringComparison.OrdinalIgnoreCase));
            var formats = result.Process.StandardOutput.Any(line => line.Contains("Available formats", StringComparison.OrdinalIgnoreCase));
            var category = Category();
            Directory.CreateDirectory(evidence);
            await File.WriteAllTextAsync(Path.Combine(evidence, $"deno-ejs-{version}.txt"),
                $"Exit={result.Process.ExitCode}; owned Deno={denoSeen}; provider activity={provider}; format table={formats}; reason={category}.", token);
            Assert.True(result.Process.IsSuccess && denoSeen && provider && formats,
                $"Exit={result.Process.ExitCode}; owned Deno={denoSeen}; provider activity={provider}; format table={formats}; reason={category}.");

            string Category()
            {
                var stderr = result.Process.StandardErrorText;
                bool Has(string value) => stderr.Contains(value, StringComparison.OrdinalIgnoreCase);
                if (Has("confirm you’re not a bot") || Has("confirm you're not a bot")) return "Source requested bot confirmation";
                if (Has("certificate verify failed")) return "TLS verification failed";
                if (Has("HTTP Error 403")) return "Source returned HTTP 403";
                if (Has("HTTP Error 429")) return "Source returned HTTP 429";
                if (Has("challenge solving failed") || Has("signature solving failed")) return "Challenge solving failed";
                if (Has("timed out") || Has("connection reset") || Has("failed to download")) return "Source network error";
                return result.Process.IsSuccess ? "No classified error" : "Unclassified upstream error";
            }
        }
        finally { await services.ShutdownAsync(); }
    }
}
