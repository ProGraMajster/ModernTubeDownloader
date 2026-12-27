using System.Globalization;
using System.Text;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class DownloadArchiveTransferTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("mtd-archive-transfer-").FullName;

    private DownloadArchiveService Open(string folder)
    {
        var paths = AppPaths.Create(Path.Combine(root, folder));
        paths.EnsureCreated();
        return new DownloadArchiveService(paths);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("disk-full")]
    [InlineData("collision")]
    public async Task ArchiveFailureAfterFirstBytesPreservesForeignFilesAndAllowsRetry(string fault)
    {
        var archive = Open("source");
        var input = Path.Combine(root, "input.txt");
        var output = Path.Combine(root, "export.txt");
        var unrelated = Path.Combine(root, ".mtd-archive-unrelated.tmp");
        await File.WriteAllTextAsync(unrelated, "not our file");
        var expected = Enumerable.Range(1, 50_000).Select(i => "youtube ID" + i.ToString("D5", CultureInfo.InvariantCulture));
        await File.WriteAllLinesAsync(input, expected);
        Assert.Equal((50_000, 0), await archive.ImportAsync("list", input, default));
        using var cancel = new CancellationTokenSource();
        var previous = StoreWriteTrace.Observer;
        var reached = false;
        try
        {
            StoreWriteTrace.Observer = (file, bytes) =>
            {
                if (file != "archive.pending" || reached) return;
                reached = true;
                Assert.InRange(bytes, 1, new FileInfo(input).Length - 1);
                Assert.False(File.Exists(output));
                var stage = Assert.Single(Directory.GetFiles(root, "*.tmp"), path => path != unrelated);
                Assert.Throws<IOException>(() => File.Move(stage, stage + ".foreign"));
                if (fault == "cancel") cancel.Cancel();
                if (fault == "disk-full") throw new IOException("Synthetic disk full", unchecked((int)0x80070070));
                if (fault == "collision") File.WriteAllText(output, "foreign destination");
            };
            if (fault == "cancel")
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => archive.ExportAsync("list", output, cancel.Token));
            else
                await Assert.ThrowsAsync<IOException>(() => archive.ExportAsync("list", output, cancel.Token));
        }
        finally { StoreWriteTrace.Observer = previous; }

        Assert.True(reached);
        Assert.Equal(unrelated, Assert.Single(Directory.GetFiles(root, "*.tmp")));
        Assert.Equal("not our file", await File.ReadAllTextAsync(unrelated));
        if (fault == "collision")
        {
            Assert.Equal("foreign destination", await File.ReadAllTextAsync(output));
            await Assert.ThrowsAsync<IOException>(() => archive.ExportAsync("list", output, default));
            Assert.Equal("foreign destination", await File.ReadAllTextAsync(output));
            File.Move(output, Path.Combine(root, "preserved.txt"));
        }
        Assert.False(File.Exists(output));
        await archive.ExportAsync("list", output, default);
        Assert.Equal(expected, File.ReadLines(output));
        Assert.Equal(unrelated, Assert.Single(Directory.GetFiles(root, "*.tmp")));
    }

    [Fact]
    public async Task TwoLongIdImportsRoundTripEveryIdentityIntoAnEmptyProfile()
    {
        var source = Open("source");
        var input = Path.Combine(root, "rows.txt");
        var output = Path.Combine(root, "export.txt");
        var restored = Path.Combine(root, "restored.txt");
        static IEnumerable<string> Rows(int start, int count) =>
            Enumerable.Range(start, count).Select(i => "youtube " + i.ToString("D128", CultureInfo.InvariantCulture));
        for (var batch = 0; batch < 2; batch++)
        {
            await File.WriteAllLinesAsync(input, Rows(batch * 31_000 + 1, 31_000));
            Assert.Equal((31_000, 0), await source.ImportAsync("list", input, default));
        }
        await source.ExportAsync("list", output, default);
        Assert.Equal(8_556_000, new FileInfo(output).Length);
        Assert.Equal((62_000, 0), await Open("destination").ImportAsync("list", output, default));
        await Open("destination").ExportAsync("list", restored, default);
        Assert.Equal(Rows(1, 62_000), File.ReadLines(restored));
        Assert.Equal(File.ReadLines(output), File.ReadLines(restored));
    }

    [Theory]
    [InlineData(8_388_607)]
    [InlineData(8_388_608)]
    [InlineData(8_388_609)]
    [InlineData(19_499_999)]
    [InlineData(19_500_000)]
    [InlineData(19_500_001)]
    public async Task BoundedTextAcceptsLegacySizesAndRejectsOversizedInputBeforeMutation(int bytes)
    {
        var archive = Open("source");
        var input = Path.Combine(root, "rows.txt");
        await using (var stream = File.Create(input))
        {
            await stream.WriteAsync("youtube before\r\n#"u8.ToArray());
            var filler = new byte[65536];
            Array.Fill(filler, (byte)'x');
            while (stream.Position < bytes - 2)
                await stream.WriteAsync(filler.AsMemory(0, (int)Math.Min(filler.Length, bytes - 2 - stream.Position)));
            await stream.WriteAsync("\r\n"u8.ToArray());
        }
        Assert.Equal(bytes, new FileInfo(input).Length);
        if (bytes <= 19_500_000)
            Assert.Equal((1, 0), await archive.ImportAsync("list", input, default));
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => archive.ImportAsync("list", input, default));
            Assert.Equal("Archive.TooLarge", error.Message);
            Assert.Empty(await archive.SearchAsync("list", "", 1, default));
        }
    }

    [Fact]
    public async Task LargestCanonicalTextFitsTheExistingStoreAndKeepsAllIdentities()
    {
        var provider = new string('p', 64);
        var expected = Enumerable.Range(1, 100_000).Select(i => provider + " " + i.ToString("D128", CultureInfo.InvariantCulture));
        var input = Path.Combine(root, "rows.txt");
        var output = Path.Combine(root, "export.txt");
        await File.WriteAllLinesAsync(input, expected);
        Assert.Equal(19_500_000, new FileInfo(input).Length);
        Assert.Equal((100_000, 0), await Open("source").ImportAsync("list", input, default));
        await Open("source").ExportAsync("list", output, default);
        Assert.Equal(expected, File.ReadLines(output));
    }

    [Fact]
    public async Task DuplicateAtTheEntryLimitIsIgnoredAndAnAdditionalIdentityCannotPartiallyCommit()
    {
        var archive = Open("source");
        var input = Path.Combine(root, "rows.txt");
        var expected = Enumerable.Range(1, 100_000).Select(i => "youtube " + i.ToString("D6", CultureInfo.InvariantCulture));
        await File.WriteAllLinesAsync(input, expected.Append("YouTube 100000"));
        Assert.Equal((100_000, 1), await archive.ImportAsync("list", input, default));
        await File.AppendAllTextAsync(input, "youtube extra\n");
        await Assert.ThrowsAsync<InvalidDataException>(() => archive.ImportAsync("empty", input, default));
        Assert.Empty(await archive.SearchAsync("empty", "", 1, default));
        await File.WriteAllLinesAsync(input, ["youtube 100000", "youtube extra"]);
        await Assert.ThrowsAsync<InvalidDataException>(() => archive.ImportAsync("list", input, default));
        var result = Path.Combine(root, "result.txt");
        await Open("source").ExportAsync("list", result, default);
        Assert.Equal(expected, File.ReadLines(result));
    }

    [Fact]
    public async Task CorruptOrCancelledTextNeverCommitsValidatedPrefix()
    {
        var archive = Open("source");
        var input = Path.Combine(root, "rows.txt");
        await File.WriteAllTextAsync(input, "# UTF-16\r\nyoutube kept", Encoding.Unicode);
        Assert.Equal((1, 0), await archive.ImportAsync("list", input, default));
        var store = Path.Combine(root, "source", "download-archives", "list.json");
        var original = await File.ReadAllBytesAsync(store);
        foreach (var tail in new byte[][] { [0xe2, 0x82], [0], "incomplete"u8.ToArray() })
        {
            byte[] malformed = [.. "youtube new\r\n"u8, .. tail];
            await File.WriteAllBytesAsync(input, malformed);
            await Assert.ThrowsAsync<InvalidDataException>(() => archive.ImportAsync("list", input, default));
            Assert.Equal(original, await File.ReadAllBytesAsync(store));
        }

        await File.WriteAllTextAsync(input, "youtube new\n");
        using var cancellation = new CancellationTokenSource();
        var previous = StoreWriteTrace.Observer;
        try
        {
            StoreWriteTrace.Observer = (file, _) =>
            {
                if (file != "list.json") return;
                cancellation.Cancel();
                cancellation.Token.ThrowIfCancellationRequested();
            };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => archive.ImportAsync("list", input, cancellation.Token));
        }
        finally { StoreWriteTrace.Observer = previous; }
        Assert.Equal(original, await File.ReadAllBytesAsync(store));
        Assert.Equal((1, 0), await archive.ImportAsync("list", input, default));
    }

    public void Dispose() => Directory.Delete(root, true);
}
