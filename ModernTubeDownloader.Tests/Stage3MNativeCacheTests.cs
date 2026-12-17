using System.Security.Cryptography;
using System.Text.Json;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;
using Xunit.Abstractions;

namespace ModernTubeDownloader.Tests;

public sealed class Stage3MNativeCacheTests(ITestOutputHelper output)
{
    [Stage3MNativeTheory]
    [InlineData("2026.12.06", "MTD_STAGE3D_OLD")]
    [InlineData("2026.12.12", "MTD_STAGE3D_NEW")]
    [Trait("Fixture", "Stage3MNative")]
    public async Task VerifiedBinaryStoresAndReusesARealCacheEntryThroughThePrivateAdapter(string version, string executableEnv)
    {
        var fixturePath = Environment.GetEnvironmentVariable("MTD_STAGE3M_FIXTURE")!;
        var fixture = JsonSerializer.Deserialize<Fixture>(await File.ReadAllTextAsync(fixturePath))!;
        var executable = Assert.IsType<string>(Environment.GetEnvironmentVariable(executableEnv));
        var scope = version == Stage3MCacheTests.Older.Version ? Stage3MCacheTests.Older : Stage3MCacheTests.Newer;
        using (var stream = File.OpenRead(executable))
            Assert.Equal(scope.RuntimeSha256, Convert.ToHexStringLower(SHA256.HashData(stream)));
        var directory = Directory.CreateTempSubdirectory("mtd-3m-native-");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        try
        {
            var profile = AppPaths.Create(Path.Combine(directory.FullName, "profile"));
            profile.EnsureCreated();
            var process = new AsyncProcessRunner(new NullAppLogger());
            var flags = YtDlpExpertService.Prepare("--print id -- https://soundcloud.com/fixture/sample");
            var toolsProfile = directory.CreateSubdirectory("tool-profile").FullName;
            var env = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SSL_CERT_FILE"] = fixture.Certificate, ["NO_PROXY"] = "", ["USERPROFILE"] = toolsProfile,
                ["APPDATA"] = directory.CreateSubdirectory("roaming").FullName,
                ["LOCALAPPDATA"] = directory.CreateSubdirectory("local").FullName,
                ["XDG_CACHE_HOME"] = directory.CreateSubdirectory("default-cache").FullName,
                ["XDG_CONFIG_HOME"] = directory.CreateSubdirectory("config").FullName,
                ["TMP"] = directory.CreateSubdirectory("temp").FullName
            };
            var cached = new ExpertCache(profile);
            var first = await Run(cached, cache: true);
            Assert.Equal(4, first.Requests);
            Assert.Contains("[debug] Saving soundcloud.client_id to cache", first.Result.StandardErrorText);
            var snapshot = await cached.InspectAsync(scope, limit.Token);
            var stored = Assert.Single(snapshot.Plan!.Approved);
            var afterRestart = new ExpertCache(profile);
            var warm = await Run(afterRestart, cache: true);
            Assert.Equal(2, warm.Requests);
            Assert.Contains("[debug] Loading soundcloud.client_id from cache", warm.Result.StandardErrorText);
            Assert.DoesNotContain("Saving soundcloud.client_id", warm.Result.StandardErrorText);
            var cold = await Run(afterRestart, cache: false);
            Assert.Equal(4, cold.Requests);
            Assert.DoesNotContain("soundcloud.client_id", cold.Result.StandardErrorText);
            var unchanged = Assert.Single((await afterRestart.InspectAsync(scope, limit.Token)).Plan!.Approved);
            Assert.Equal(stored, unchanged);
            Assert.Equal(ExpertCacheEntryState.Removed, Assert.Single((await afterRestart.ClearAsync(snapshot.Plan, limit.Token)).Rows).State);
            var afterClear = await Run(new ExpertCache(profile), cache: true);
            Assert.Equal(4, afterClear.Requests);
            Assert.Contains("[debug] Saving soundcloud.client_id to cache", afterClear.Result.StandardErrorText);
            output.WriteLine($"{version}: cold=4, warm=2, disabled=4, cleared=4 requests; owned=1; logical bytes={stored.Entry.Bytes}; SHA-256={stored.Entry.Hash}");

            async Task<(int Requests, ProcessRunResult Result)> Run(ExpertCache owner, bool cache)
            {
                var args = flags.Arguments.ToList();
                // These two arguments connect only the test process to a certificate-verified loopback
                // origin with no upstream forwarding. They are outside the production Expert grammar.
                args.InsertRange(0, ["--proxy", fixture.Proxy, "--compat-options", "no-certifi"]);
                using var uncached = cache ? null : owner.EnterUtility();
                using var use = cache ? await owner.BeginUseAsync(scope, limit.Token) : null;
                use?.Configure(args);
                var before = File.Exists(fixture.Requests) ? File.ReadLines(fixture.Requests).Count() : 0;
                var result = await process.RunAsync(new(executable, args, directory.FullName)
                    { EnvironmentOverrides = env, CaptureCharactersPerStream = 512 * 1024 }, limit.Token);
                Assert.True(result.IsSuccess, result.StandardErrorText);
                Assert.False(result.OutputTruncated);
                Assert.Equal("310511268", result.StandardOutputText.Trim());
                if (use is not null)
                {
                    use.ObserveDiagnostics(result.StandardErrorText);
                    await use.CommitAsync(limit.Token);
                }
                return (File.ReadLines(fixture.Requests).Count() - before, result);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private sealed record Fixture(string Proxy, string Certificate, string Requests);
}

internal sealed class Stage3MNativeTheoryAttribute : TheoryAttribute
{
    public Stage3MNativeTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("MTD_STAGE3M_FIXTURE") is null)
            Skip = "Run the opt-in Stage 3M loopback fixture with both approved x64 executables.";
    }
}
