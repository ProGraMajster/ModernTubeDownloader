using System.Runtime.InteropServices;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Services;

internal enum YtDlpReviewStatus { Reviewed, Newer, Older, UnreviewedBuild, Custom }

internal sealed record YtDlpRuntimeEvidence(YtDlpRuntimeIdentity Identity, YtDlpReviewStatus Status,
    IReadOnlySet<string> AdvertisedOptions, IReadOnlySet<string>? Policies = null)
{
    internal bool Allows(string policy) => Status == YtDlpReviewStatus.Reviewed &&
        (Policies?.Contains(policy) ?? YtDlpReviewedReleases.Allows(Identity, policy));
}

internal sealed class YtDlpRuntimeVerifier(AsyncProcessRunner runner)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private (string Path, FileStamp Stamp, bool Managed, YtDlpRuntimeTrust Trust, YtDlpRuntimeEvidence Evidence)? latest;

    // Keep this handle through composition and execution. Windows will refuse writes and
    // replacement while the bytes we inspected are leased.
    internal static FileStream OpenLeasedExecutable(ToolUsageLease tool)
    {
        try { return new(tool.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw new YtDlpJobOptionException(YtDlpJobOptionError.ComponentsUnavailable); }
    }

    internal async Task<YtDlpRuntimeEvidence> InspectAsync(ToolUsageLease tool, FileStream executable, CancellationToken token,
        string? requiredPolicy = null, YtDlpRuntimeTrust? trust = null)
    {
        trust ??= YtDlpRuntimeTrust.Embedded;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var stamp = FileStamp.Read(executable);
            if (stamp is { } current && latest is { } cached && ReferenceEquals(cached.Trust, trust) && cached.Stamp == current &&
                cached.Managed == tool.Managed && cached.Path.Equals(tool.ExecutablePath, StringComparison.OrdinalIgnoreCase))
            {
                if (requiredPolicy is not null && !cached.Evidence.Allows(requiredPolicy))
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
                return cached.Evidence;
            }

            var architecture = ReadArchitecture(executable);
            executable.Position = 0;
            var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(executable, token).ConfigureAwait(false));
            var candidate = trust.Approved.SingleOrDefault(release => release.Architecture == architecture &&
                string.Equals(release.Sha256, digest, StringComparison.OrdinalIgnoreCase));
            if (trust.Withdrawn(digest) || requiredPolicy is not null && candidate?.CompatiblePolicies.Contains(requiredPolicy) != true)
                throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            YtDlpRuntimeEvidence evidence;
            try
            {
                var versionOutput = await ProbeAsync(tool, "--version", timeout.Token).ConfigureAwait(false);
                var version = versionOutput.StandardOutputText.Trim();
                if (!versionOutput.IsSuccess || version.Length is 0 or > 64 ||
                    !version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
                var approved = candidate?.Version == version ? candidate : null;
                var status = approved is not null ? YtDlpReviewStatus.Reviewed : Classify(version, digest, tool.Managed, architecture);
                var identity = new YtDlpRuntimeIdentity(version, approved?.Variant ??
                    $"windows-{architecture}-{(tool.Managed ? "managed-unreviewed" : "custom")}", digest);
                if (trust.Withdrawn(digest, version) || requiredPolicy is not null && approved?.CompatiblePolicies.Contains(requiredPolicy) != true)
                    throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
                IReadOnlySet<string> options = approved is not null
                    ? YtDlpOptionCatalog.ReviewedLegacy.Options.Select(option => option.Name).ToHashSet(StringComparer.Ordinal)
                    : await InspectHelpAsync(tool, timeout.Token).ConfigureAwait(false);
                evidence = new(identity, status, options, approved?.CompatiblePolicies);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
            }
            catch (ExternalProcessException)
            {
                throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
            }

            latest = stamp is { } stable ? (tool.ExecutablePath, stable, tool.Managed, trust, evidence) : null;
            return evidence;
        }
        finally { gate.Release(); }
    }

    private static string ReadArchitecture(FileStream file)
    {
        try
        {
            using var pe = new PEReader(file, PEStreamOptions.LeaveOpen);
            return pe.PEHeaders.CoffHeader.Machine switch
            {
                Machine.Amd64 => "x64",
                Machine.Arm64 => "arm64",
                Machine.I386 => "x86",
                _ => "unknown"
            };
        }
        catch (BadImageFormatException) { return "unknown"; }
    }

    internal static YtDlpReviewStatus Classify(string version, string digest, bool managed, string architecture = "x64")
    {
        if (YtDlpReviewedReleases.Find(version, architecture, digest) is not null)
            return YtDlpReviewStatus.Reviewed;
        if (!managed) return YtDlpReviewStatus.Custom;
        if (Version.TryParse(version, out var actual) && Version.TryParse(YtDlpSubtitlePolicy.Version, out var known))
        {
            if (actual > known) return YtDlpReviewStatus.Newer;
            if (actual < known) return YtDlpReviewStatus.Older;
        }
        return YtDlpReviewStatus.UnreviewedBuild;
    }

    internal static System.Collections.Immutable.ImmutableArray<string> RuntimeRestrictions { get; } =
        ["--no-plugin-dirs", "--no-remote-components", "--no-js-runtimes"];

    private Task<ProcessRunResult> ProbeAsync(ToolUsageLease tool, string option, CancellationToken token) =>
        runner.RunAsync(new ProcessRunRequest(tool.ExecutablePath, ["--ignore-config", .. RuntimeRestrictions, option])
        { CaptureCharactersPerStream = 256 * 1024, EnvironmentOverrides = new Dictionary<string, string> { ["PATH"] = "" } }, token);

    private async Task<IReadOnlySet<string>> InspectHelpAsync(ToolUsageLease tool, CancellationToken token)
    {
        var help = await ProbeAsync(tool, "--help", token).ConfigureAwait(false);
        if (!help.IsSuccess || help.OutputTruncated)
            throw new YtDlpJobOptionException(YtDlpJobOptionError.RuntimeUnsupported);
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match row in Regex.Matches(help.StandardOutputText,
                     @"(?m)^ {2,8}(?:-[a-zA-Z0-9], )?(--[a-z][a-z0-9-]*)(?:[ \r]|$)"))
            result.Add(row.Groups[1].Value);
        return result;
    }

    private readonly record struct FileStamp(ulong Volume, ulong IdLow, ulong IdHigh, long Created, long Written,
        long Changed, long Length)
    {
        internal static FileStamp? Read(FileStream file)
        {
            if (!GetBasic(file.SafeFileHandle, FileInfoClass.Basic, out var basic, Marshal.SizeOf<BasicInfo>()) ||
                !GetId(file.SafeFileHandle, FileInfoClass.Id, out var id, Marshal.SizeOf<IdInfo>()))
                return null; // No reliable change token on this file system. Rehash under the lease.
            return new(id.Volume, id.Low, id.High, basic.Creation, basic.Write, basic.Changed, file.Length);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public long Creation, Access, Write, Changed;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IdInfo
    {
        public ulong Volume, Low, High;
    }

    private enum FileInfoClass { Basic = 0, Id = 18 }

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetBasic(SafeFileHandle file, FileInfoClass infoClass, out BasicInfo info, int size);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetId(SafeFileHandle file, FileInfoClass infoClass, out IdInfo info, int size);
}
