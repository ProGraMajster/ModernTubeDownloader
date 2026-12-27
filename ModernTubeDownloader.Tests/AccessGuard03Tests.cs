using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Utilities;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Theory, Trait("Fixture", "Stage3X")]
    [InlineData("--username", "-u")]
    [InlineData("--password", "-p")]
    [InlineData("--netrc", "-n")]
    [InlineData("--netrc-location")]
    [InlineData("--video-password")]
    [InlineData("--client-certificate")]
    [InlineData("--client-certificate-key")]
    [InlineData("--client-certificate-password")]
    [InlineData("--twofactor", "-2")]
    [InlineData("--ap-mso")]
    [InlineData("--ap-username")]
    [InlineData("--ap-password")]
    [InlineData("--plugin-dirs")]
    [InlineData("--remote-components")]
    [InlineData("--mark-watched")]
    [InlineData("--enable-file-urls")]
    [InlineData("--netrc-cmd")]
    [InlineData("--downloader-args", "--external-downloader-args")]
    [InlineData("--legacy-server-connect")]
    [InlineData("--no-check-certificates")]
    [InlineData("--prefer-insecure", "--prefer-unsecure")]
    [InlineData("--print-traffic")]
    [InlineData("--no-windows-filenames")]
    [InlineData("--force-overwrites", "--yes-overwrites")]
    [InlineData("--no-clean-info-json", "--no-clean-infojson")]
    [InlineData("--postprocessor-args", "--ppa")]
    [InlineData("--xattrs", "--xattr")]
    [InlineData("--exec")]
    [InlineData("--use-postprocessor")]
    public async Task AccessGuard03RefusesEverySpellingBeforeRuntimeOrProcess(string name, string? alias = null)
    {
        var group = Assert.IsType<YtDlpOptionDefinition>(YtDlpOptionCatalog.ReviewedLegacy.FindExact(name));
        string[] expected = alias is null ? [name] : [name, alias];
        Assert.Equal(expected.Order(), group.Spellings.Order());
        var paths = AppPaths.Create(Path.Combine(root, "profile"));
        paths.EnsureCreated();
        var runner = new AccessGuard03Probe();
        // Even a runtime lookup is too late. Keep the tool manager unavailable.
        var expert = new YtDlpExpertService(paths, null!, utilityRunner: runner);
        var marker = "SYNTHETIC_" + Guid.NewGuid().ToString("N");
        const string tail = "--simulate -- https://source.example.test/clip.mp4";
        var file = Path.Combine(root, "access.conf");
        foreach (var spelling in group.Spellings)
        {
            var input = string.Join(" ", Enumerable.Repeat(marker, group.Arity).Prepend(spelling));
            var legacy = Assert.Throws<CustomArgumentException>(() => CommandLineArgumentTokenizer.ParseSafeYtDlpArguments(input));
            Assert.Equal("managed:" + name, legacy.Reason);
            Assert.DoesNotContain(marker, legacy.ToString());
            foreach (var version in new[] { "2026.12.06", "2026.12.12" })
            {
                var direct = await Assert.ThrowsAsync<ArgumentException>(() => expert.RunAsync(input + " " + tail, version, null, default));
                Assert.Equal("Expert.Blocked", direct.Message);
                Assert.DoesNotContain(marker, direct.ToString());
                await File.WriteAllTextAsync(file, input);
                var config = await Assert.ThrowsAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(file, tail, default, version));
                Assert.Equal("Expert.Blocked", config.Message);
                Assert.DoesNotContain(marker, config.ToString());
                await File.WriteAllTextAsync(file, $"--alias --mtd-case '{input}'\n--mtd-case");
                var expansion = await Assert.ThrowsAsync<ArgumentException>(() => YtDlpExpertConfiguration.PrepareAsync(file, tail, default, version));
                Assert.Equal("Expert.ConfigScope", expansion.Message);
                Assert.DoesNotContain(marker, expansion.ToString());
                Assert.Equal(0, runner.Starts);
            }
        }
    }

    private sealed class AccessGuard03Probe : IProcessRunner
    {
        public int Starts { get; private set; }
        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken token)
        {
            Starts++;
            throw new InvalidOperationException("Unexpected launch.");
        }
    }
}
