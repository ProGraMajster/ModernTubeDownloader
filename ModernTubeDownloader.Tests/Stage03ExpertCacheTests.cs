using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed partial class WorkflowIntegrationTests
{
    [Fact]
    public async Task Stage03ExpertCacheSelectionIsBoundToOneReceiptOneProfileAndOneBuild()
    {
        var scope = Stage3MCacheTests.Older;
        var other = Stage3MCacheTests.Newer;
        var profile = AppPaths.Create(Directory.CreateDirectory(Path.Combine(root, "first")).FullName);
        var second = AppPaths.Create(Directory.CreateDirectory(Path.Combine(root, "second")).FullName);
        var cache = new ExpertCache(profile);
        await Stage3MCacheTests.SeedAsync(cache, scope, 2);
        await Stage3MCacheTests.SeedAsync(cache, other, 1);
        var first = (await cache.InspectAsync(scope, default)).Plan!;
        var chosen = first.Approved[1].Entry.Key;
        var foreign = Path.Combine(profile.RootDirectory, "expert-cache", scope.RuntimeSha256, "foreign.keep");
        await File.WriteAllTextAsync(foreign, "foreign");
        var reopened = new ExpertCache(profile);
        Assert.Equal(ExpertCacheState.Unsafe, (await new ExpertCache(second).ClearAsync(first, default, chosen)).State);
        using (var use = await cache.BeginUseAsync(scope, default))
        {
            Assert.Equal(2, Directory.GetFiles(use.DirectoryPath, "*.json", SearchOption.AllDirectories).Length);
            Assert.Equal(ExpertCacheState.Busy, (await reopened.ClearAsync(first, default, chosen)).State);
        }
        var invalid = (await reopened.InspectAsync(scope, default)).Plan!;
        Assert.Equal(ExpertCacheState.Unsafe, (await reopened.ClearAsync(invalid, default, Guid.NewGuid())).State);
        var approved = (await reopened.InspectAsync(scope, default)).Plan!;
        var removed = Assert.Single((await reopened.ClearAsync(approved, default, chosen)).Rows);
        Assert.Equal(ExpertCacheEntryState.Removed, removed.State);
        Assert.Equal(chosen, removed.Receipt);
        Assert.Equal(ExpertCacheState.Unsafe, (await reopened.ClearAsync(approved, default)).State);
        Assert.Equal(first.Approved[0].Entry.Key, Assert.Single((await cache.InspectAsync(scope, default)).Plan!.Approved).Entry.Key);
        Assert.Single((await cache.InspectAsync(other, default)).Plan!.Approved);
        Assert.Equal("foreign", await File.ReadAllTextAsync(foreign));
    }
}
