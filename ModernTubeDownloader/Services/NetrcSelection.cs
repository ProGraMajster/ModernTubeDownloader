using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;

namespace ModernTubeDownloader.Services;

/// <summary>One explicitly selected local file for one exact HTTPS host. The caller owns transport
/// policy. No home-directory lookup, macros, shell invocation or credentials retained by the selection.</summary>
internal sealed class NetrcSelection : IDisposable
{
    private const string InvalidKey = "Authentication.NetrcInvalid";
    private const int MaximumBytes = 8192;
    private readonly Lock gate = new();
    private readonly string path;
    private readonly PublicationFileIdentity identity;
    private byte[]? hash;

    private NetrcSelection(Input input)
    {
        path = input.Path;
        identity = input.Identity;
        hash = SHA256.HashData(input.Bytes);
    }

    internal static NetrcSelection Select(string filePath, string asciiDnsHost)
    {
        using var input = new Input(filePath, asciiDnsHost);
        return new NetrcSelection(input);
    }

    // Validate before the anonymous HEAD without materializing either secret.
    // Open repeats this check after the server's challenge and consumes the selection.
    internal void Verify(string asciiDnsHost)
    {
        lock (gate)
        {
            if (hash is null) throw Invalid();
            using var input = new Input(path, asciiDnsHost, this);
        }
    }

    internal (string User, string Password) Open(string asciiDnsHost)
    {
        lock (gate)
        {
            if (hash is null) throw Invalid();
            try
            {
                using var input = new Input(path, asciiDnsHost, this);
                return (Encoding.ASCII.GetString(input.Bytes.AsSpan(input.User)),
                    Encoding.ASCII.GetString(input.Bytes.AsSpan(input.Password)));
            }
            finally { Clear(); } // A declined or failed attempt also consumes the approval.
        }
    }

    public void Dispose()
    {
        lock (gate) Clear();
    }

    private void Clear()
    {
        if (hash is not null) CryptographicOperations.ZeroMemory(hash);
        hash = null;
    }

    private sealed class Input : IDisposable
    {
        internal readonly string Path;
        internal readonly PublicationFileIdentity Identity;
        internal readonly byte[] Bytes = [];
        internal readonly Range User, Password;

        internal Input(string source, string host, NetrcSelection? expected = null)
        {
            try
            {
                ValidateHost(host);
                Path = OrganizerPathSafety.LocalPath(source);
                using var directory = OrganizerPathSafety.HoldDirectory(
                    System.IO.Path.GetDirectoryName(Path) ?? throw Invalid(), false, InvalidKey);
                using var handle = ToolCleanupFile.Open(Path, directory: false, deleteAccess: false);
                Identity = PublicationFileIdentity.Read(handle) ?? throw Invalid();
                var length = RandomAccess.GetLength(handle);
                if (!ToolCleanupFile.HasSingleLink(handle) || length is < 1 or > MaximumBytes ||
                    expected is not null && Identity != expected.identity) throw Invalid();
                Bytes = new byte[(int)length];
                for (var offset = 0; offset < Bytes.Length;)
                {
                    var read = RandomAccess.Read(handle, Bytes.AsSpan(offset), offset);
                    if (read == 0) throw Invalid();
                    offset += read;
                }
                if (expected is not null)
                {
                    Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
                    SHA256.HashData(Bytes, digest);
                    var unchanged = CryptographicOperations.FixedTimeEquals(digest, expected.hash);
                    CryptographicOperations.ZeroMemory(digest);
                    if (!unchanged) throw Invalid();
                }
                (User, Password) = Parse(Bytes, host);
                if (!ToolCleanupFile.HasSingleLink(handle)) throw Invalid();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
                ArgumentException or FormatException or NotSupportedException or CryptographicException or System.Security.SecurityException)
            {
                Dispose();
                throw Invalid();
            }
        }

        public void Dispose() => CryptographicOperations.ZeroMemory(Bytes);
    }

    private static void ValidateHost(string host)
    {
        if (host is not { Length: > 0 and <= 253 } || Uri.CheckHostName(host) != UriHostNameType.Dns) throw Invalid();
        var labels = host.Split('.');
        if (labels.Length < 2 || labels[^1].All(char.IsAsciiDigit)) throw Invalid();
        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-' ||
                label.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-')) throw Invalid();
        }
        var idn = new IdnMapping { UseStd3AsciiRules = true };
        if (idn.GetAscii(idn.GetUnicode(host)) != host) throw Invalid();
    }

    // Exactly six unquoted ASCII tokens. Only space, tab, LF and CRLF separate tokens.
    // Parse the original buffer so selection never materializes credential strings.
    private static (Range User, Range Password) Parse(ReadOnlySpan<byte> bytes, string host)
    {
        var offset = 0;
        if (!bytes[Token(bytes, ref offset)].SequenceEqual("machine"u8) ||
            !bytes[Token(bytes, ref offset)].SequenceEqual(Encoding.ASCII.GetBytes(host)) ||
            !bytes[Token(bytes, ref offset)].SequenceEqual("login"u8)) throw Invalid();
        var user = Token(bytes, ref offset);
        if (bytes[user].Length > 256 || bytes[user].Contains((byte)':') ||
            !bytes[Token(bytes, ref offset)].SequenceEqual("password"u8)) throw Invalid();
        var password = Token(bytes, ref offset);
        SkipWhitespace(bytes, ref offset);
        if (bytes[password].Length > 1024 || offset != bytes.Length) throw Invalid();
        return (user, password);
    }

    private static Range Token(ReadOnlySpan<byte> bytes, ref int offset)
    {
        SkipWhitespace(bytes, ref offset);
        var start = offset;
        while (offset < bytes.Length && bytes[offset] > 32)
        {
            if (bytes[offset] is > 126 or (byte)'#' or (byte)'"' or (byte)'\'' or (byte)'\\') throw Invalid();
            offset++;
        }
        if (offset == start) throw Invalid();
        return start..offset;
    }

    private static void SkipWhitespace(ReadOnlySpan<byte> bytes, ref int offset)
    {
        while (offset < bytes.Length)
        {
            if (bytes[offset] is 9 or 10 or 32) offset++;
            else if (bytes[offset] == 13 && offset + 1 < bytes.Length && bytes[offset + 1] == 10) offset += 2;
            else break;
        }
    }

    private static InvalidDataException Invalid() => new(InvalidKey);
}
