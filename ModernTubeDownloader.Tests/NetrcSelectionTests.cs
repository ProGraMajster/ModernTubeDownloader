using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using ModernTubeDownloader.Authentication;
using ModernTubeDownloader.Services;

namespace ModernTubeDownloader.Tests;

public sealed class NetrcSelectionTests : IDisposable
{
    private const string Host = "media.example.invalid";
    private readonly string root = Directory.CreateTempSubdirectory("mtd-netrc-").FullName;
    private readonly string user = Guid.NewGuid().ToString("N") + "@example.invalid";
    private readonly string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(18)) + ":!";
    private string FileName => Path.Combine(root, "selected.netrc");
    private string Record => $"machine {Host} login {user} password {password}";

    public NetrcSelectionTests() => AuthenticationFiles.EnsurePrivateDirectory(root);

    [Fact]
    public void SingleCanonicalMachineOpensOnceWithoutPublishingAPathOrCopy()
    {
        File.WriteAllText(FileName, $"\tmachine {Host}\r\n  login\t{user}\n  password {password}\r\n");
        var digest = SHA256.HashData(File.ReadAllBytes(FileName));
        using var selection = NetrcSelection.Select(FileName, Host);
        Assert.Equal("{}", JsonSerializer.Serialize(selection));
        Assert.Equal(typeof(NetrcSelection).FullName, selection.ToString());
        var result = selection.Open(Host);
        Assert.True(result.User == user && result.Password == password);
        Refused(() => selection.Open(Host));
        Assert.Equal(FileName, Assert.Single(Directory.GetFiles(root)));
        Assert.Equal(digest, SHA256.HashData(File.ReadAllBytes(FileName)));
        using var exclusive = File.Open(FileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void RejectsUnknownDirectivesAmbiguousTokensAndUnboundedInput()
    {
        foreach (var invalid in new[]
        {
            "", " ", Record + "\n" + Record, "default login " + user + " password " + password,
            Record + "\ndefault", "macdef init\n" + Record + "\n\n", Record + "\nmacdef init\n\n",
            $"machine {Host} password {password} login {user}", $"machine {Host} login {user}",
            $"machine {Host} login {user} password ", $"machine {Host} user {user} password {password}",
            $"machine {Host} login {user} login {user} password {password}", Record + " account other",
            Record + " password other", Record + "\n# comment", Record + "#trailing", Record + "\\",
            Record.Replace(user, "prefix:" + user), Record.Replace(password, "\"" + password + "\""),
            Record.Replace(password, "'" + password + "'"), Record.Replace(" login", "\rlogin"),
            Record.Replace(user, new string('a', 257)), Record.Replace(password, new string('a', 1025)),
            Record + "\0", Record + "\x1b", Record + "\u007f", Record + "ą", "\ufeff" + Record,
            Record.PadRight(8193)
        })
        {
            File.WriteAllText(FileName, invalid);
            Refused(() => NetrcSelection.Select(FileName, Host));
        }
        File.WriteAllText(FileName, Record.PadRight(8192));
        using var selection = NetrcSelection.Select(FileName, Host);
        Assert.True(selection.Open(Host).User == user);
    }

    [Fact]
    public void RejectsNonCanonicalDnsNamesEvenWhenMachineMatchesExactly()
    {
        foreach (var invalid in new[]
        {
            "", "localhost", Host.ToUpperInvariant(), Host + ".", Host + ":443", "https://" + Host,
            "user@" + Host, "*" + Host, ".invalid", "a..invalid", "-a.invalid", "a-.invalid",
            "a_b.invalid", "a.123", "test.żółć", "127.0.0.1", "[::1]", new string('a', 64) + ".invalid"
        })
        {
            File.WriteAllText(FileName, Record.Replace(Host, invalid));
            Refused(() => NetrcSelection.Select(FileName, invalid));
        }
        File.WriteAllText(FileName, Record.Replace(Host, Host.ToUpperInvariant()));
        Refused(() => NetrcSelection.Select(FileName, Host));
    }

    [Fact]
    public void WrongHostAndDisposalBothPermanentlyInvalidateTheSelection()
    {
        File.WriteAllText(FileName, Record);
        Refused(() => NetrcSelection.Select(FileName, "example.invalid"));
        using var selection = NetrcSelection.Select(FileName, Host);
        Refused(() => selection.Open("another." + Host));
        Refused(() => selection.Open(Host));
        var disposed = NetrcSelection.Select(FileName, Host);
        disposed.Dispose();
        disposed.Dispose();
        Refused(() => disposed.Open(Host));
    }

    [Fact]
    public async Task ConcurrentUseCanReleaseOnlyOneCredentialPair()
    {
        File.WriteAllText(FileName, Record);
        using var selection = NetrcSelection.Select(FileName, Host);
        var winners = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            try
            {
                var pair = selection.Open(Host);
                Assert.True(pair.User == user && pair.Password == password);
                return true;
            }
            catch (InvalidDataException error) when (error.Message == "Authentication.NetrcInvalid") { return false; }
        })));
        Assert.Single(winners, success => success);
    }

    [Fact]
    public void RequiresExplicitLocalFileAndRejectsSharedOrLockedFiles()
    {
        File.WriteAllText(FileName, Record);
        foreach (var invalid in new[] { "", "selected.netrc", root, Path.Combine(root, "missing"),
                     FileName + ":stream", Path.Combine(root, ".", "selected.netrc"), @"\\example.invalid\test\selected.netrc" })
            Refused(() => NetrcSelection.Select(invalid, Host));
        using var locked = NetrcSelection.Select(FileName, Host);
        using (File.Open(FileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Refused(() => locked.Open(Host));
            Refused(() => NetrcSelection.Select(FileName, Host));
        }
        Refused(() => locked.Open(Host));
        using var linked = NetrcSelection.Select(FileName, Host);
        Assert.True(CreateHardLinkW(Path.Combine(root, "alias"), FileName, IntPtr.Zero));
        Refused(() => linked.Open(Host));
        Refused(() => NetrcSelection.Select(FileName, Host));
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("modify")]
    [InlineData("missing")]
    public void RevalidatesFileIdentityAndDigestOnUse(string mutation)
    {
        File.WriteAllText(FileName, Record);
        var timestamp = File.GetLastWriteTimeUtc(FileName);
        using var selection = NetrcSelection.Select(FileName, Host);
        switch (mutation)
        {
            case "replace":
                File.Move(FileName, Path.Combine(root, "previous"));
                File.WriteAllText(FileName, Record);
                break;
            case "modify":
                File.WriteAllText(FileName, Record[..^1] + "+");
                break;
            case "missing":
                File.Delete(FileName);
                break;
        }
        if (File.Exists(FileName)) File.SetLastWriteTimeUtc(FileName, timestamp);
        Refused(() => selection.Open(Host));
        File.WriteAllText(FileName, Record);
        Refused(() => selection.Open(Host));
    }

    [Fact]
    public void DeniedReadDoesNotRevealThePathOrFallBackToAnotherFile()
    {
        File.WriteAllText(FileName, Record);
        using var selection = NetrcSelection.Select(FileName, Host);
        using var current = WindowsIdentity.GetCurrent();
        var file = new FileInfo(FileName);
        var acl = file.GetAccessControl();
        var deny = new FileSystemAccessRule(current.User!, FileSystemRights.ReadData, AccessControlType.Deny);
        acl.AddAccessRule(deny);
        file.SetAccessControl(acl);
        try
        {
            Refused(() => selection.Open(Host));
            Refused(() => NetrcSelection.Select(FileName, Host));
        }
        finally
        {
            acl.RemoveAccessRuleSpecific(deny);
            file.SetAccessControl(acl);
        }
    }

    [Fact]
    public async Task JunctionSubstitutionCannotRestoreEvenTheIdenticalSelectedFile()
    {
        var original = Directory.CreateDirectory(Path.Combine(root, "chosen")).FullName;
        var moved = Path.Combine(root, "moved");
        var entry = Path.Combine(original, "selected.netrc");
        File.WriteAllText(entry, Record);
        using var selection = NetrcSelection.Select(entry, Host);
        Directory.Move(original, moved);
        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/d /c mklink /J \"{original}\" \"{moved}\"",
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        try
        {
            Refused(() => selection.Open(Host));
            Refused(() => NetrcSelection.Select(entry, Host));
        }
        finally { Directory.Delete(original); }
    }

    private static void Refused(Action action)
    {
        var error = Assert.Throws<InvalidDataException>(action);
        Assert.Equal("Authentication.NetrcInvalid", error.Message);
        Assert.Null(error.InnerException);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateHardLinkW(string file, string existing, IntPtr security);

    public void Dispose() => Directory.Delete(root, recursive: true);
}
