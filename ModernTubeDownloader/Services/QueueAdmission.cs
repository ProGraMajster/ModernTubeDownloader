using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModernTubeDownloader.Services;

internal enum QueueAdmissionState { New, Accepted, Replayed, Conflict, Invalid, Expired, Full, Denied, Blocked }

internal readonly record struct QueueAdmissionResult(QueueAdmissionState State, QueueAdmissionReceipt? Receipt = null);

internal readonly record struct QueueAdmissionKey(Guid RequestId, string Fingerprint)
{
    // The creation time is part of the idempotency key. A client cannot renew a
    // retired key by changing a separate timestamp on a subsequent request.
    internal bool TryReadTimestamp(out long milliseconds)
    {
        Span<byte> bytes = stackalloc byte[16];
        RequestId.TryWriteBytes(bytes, bigEndian: true, out _);
        milliseconds = (long)(BinaryPrimitives.ReadUInt64BigEndian(bytes) >> 16);
        return RequestId.Version == 7 && (bytes[8] & 0xC0) == 0x80 &&
            milliseconds <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() &&
            Fingerprint is { Length: 64 } && Fingerprint.All(char.IsAsciiHexDigitUpper);
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
[JsonNumberHandling(JsonNumberHandling.Strict)]
internal sealed record QueueAdmissionReceipt(
    [property: JsonRequired] Guid RequestId,
    [property: JsonRequired] string Fingerprint,
    [property: JsonRequired] int Added,
    [property: JsonRequired] int DuplicatesSkipped,
    [property: JsonRequired] bool SponsorWarning);

// Part of the versioned queue document. Receipts survive completion, deletion
// and ordinary checkpoints. Never evict an unexpired receipt to admit new work.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
[JsonNumberHandling(JsonNumberHandling.Strict)]
internal sealed record QueueAdmissions(
    [property: JsonRequired] long RetiredThrough,
    [property: JsonRequired] ImmutableArray<QueueAdmissionReceipt> Entries)
{
    internal const int Capacity = 4096;
    internal const long LifetimeMs = 24 * 60 * 60 * 1000;
    internal const long FutureToleranceMs = 5 * 60 * 1000;
    internal static readonly QueueAdmissions Empty = new(0, []);

    internal void Validate()
    {
        if (Entries.IsDefaultOrEmpty || Entries.Length > Capacity || RetiredThrough < 0 ||
            RetiredThrough > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
            throw new JsonException("Invalid queue admission ledger.");
        var ids = new HashSet<Guid>(Entries.Length);
        foreach (var receipt in Entries)
        {
            if (receipt is null || receipt.Added < 0 || receipt.DuplicatesSkipped < 0 ||
                receipt.Added > int.MaxValue - receipt.DuplicatesSkipped || !ids.Add(receipt.RequestId) ||
                !new QueueAdmissionKey(receipt.RequestId, receipt.Fingerprint).TryReadTimestamp(out var issued) ||
                issued <= RetiredThrough || issued > RetiredThrough + LifetimeMs + FutureToleranceMs)
                throw new JsonException("Invalid queue admission receipt.");
        }
    }

    private long Cutoff(long now) => Math.Max(RetiredThrough, now - LifetimeMs);

    internal QueueAdmissionResult Lookup(QueueAdmissionKey key, long now)
    {
        if (!key.TryReadTimestamp(out var issued) || issued > now + FutureToleranceMs)
            return new(QueueAdmissionState.Invalid);
        var cutoff = Cutoff(now);
        if (issued <= cutoff) return new(QueueAdmissionState.Expired);
        foreach (var receipt in Entries)
            if (receipt.RequestId == key.RequestId)
                return receipt.Fingerprint == key.Fingerprint
                    ? new(QueueAdmissionState.Replayed, receipt) : new(QueueAdmissionState.Conflict);
        if (Entries.Length >= Capacity && Entries.All(receipt => IsCurrent(receipt, cutoff)))
            return new(QueueAdmissionState.Full);
        return new(QueueAdmissionState.New);
    }

    // Called only for a new key after Lookup, under the canonical checkpoint gate.
    internal QueueAdmissions Append(QueueAdmissionReceipt receipt, long now)
    {
        var cutoff = Cutoff(now);
        return new(cutoff, [.. Entries.Where(entry => IsCurrent(entry, cutoff)), receipt]);
    }

    private static bool IsCurrent(QueueAdmissionReceipt receipt, long cutoff) =>
        new QueueAdmissionKey(receipt.RequestId, receipt.Fingerprint).TryReadTimestamp(out var issued) && issued > cutoff;
}
