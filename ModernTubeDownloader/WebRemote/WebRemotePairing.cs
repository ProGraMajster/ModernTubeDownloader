using System.Security.Cryptography;
using System.Text;

namespace ModernTubeDownloader.WebRemote;

/// <summary>Volatile, single-use pairing codes and bounded opaque sessions; no credentials are persisted.</summary>
public sealed class WebRemotePairing(TimeProvider? timeProvider = null)
{
    public const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
    public const int CodeLength = 8;
    internal const int MaxSessions = 64;
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly object sync = new();
    private readonly Dictionary<string, WebRemoteSessionInfo> sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AttemptWindow> clients = new(StringComparer.Ordinal);
    private byte[] attemptKey = [];
    private string code = "";
    private byte[]? codeHash;
    private DateTimeOffset expiresAt;
    private int attempts;
    private bool active;
    private PairingCodeState state = PairingCodeState.Inactive;

    // Desktop-only metadata. Neither cookie values nor their dictionary keys
    // are device identifiers. An ID is useful only for local revocation.
    internal event EventHandler? SessionsChanged;

    internal IReadOnlyList<WebRemoteSessionInfo> Sessions
    {
        get
        {
            WebRemoteSessionInfo[] result;
            bool expired;
            lock (sync)
            {
                expired = ExpireSessions(clock.GetUtcNow());
                result = sessions.Values.OrderByDescending(session => session.CreatedAt).ThenBy(session => session.Id).ToArray();
            }
            if (expired) SessionsChanged?.Invoke(this, EventArgs.Empty);
            return result;
        }
    }

    internal bool RevokeSession(Guid id)
    {
        bool expired, revoked;
        lock (sync)
        {
            expired = ExpireSessions(clock.GetUtcNow());
            var key = sessions.FirstOrDefault(entry => entry.Value.Id == id).Key;
            revoked = key is not null && sessions.Remove(key);
        }
        if (expired || revoked) SessionsChanged?.Invoke(this, EventArgs.Empty);
        return revoked;
    }

    public PairingCodeSnapshot Snapshot
    {
        get
        {
            lock (sync)
            {
                ExpireCode(clock.GetUtcNow());
                return new(state == PairingCodeState.Available ? code.Insert(4, "-") : null, expiresAt, state);
            }
        }
    }

    public void Start()
    {
        bool changed;
        lock (sync)
        {
            changed = ResetSessions();
            attemptKey = RandomNumberGenerator.GetBytes(32);
            active = true;
            RegenerateCore();
        }
        if (changed) SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Creates a new code without logging it or disconnecting already paired devices.</summary>
    public void Regenerate()
    {
        lock (sync) if (active) RegenerateCore();
    }

    /// <summary>Ensures one usable code on enable/save, never on a repaint or countdown tick.</summary>
    public void EnsureCode()
    {
        lock (sync)
            if (active && (codeHash is null || clock.GetUtcNow() >= expiresAt)) RegenerateCore();
    }

    public void Stop()
    {
        bool changed;
        lock (sync)
        {
            active = false;
            state = PairingCodeState.Inactive;
            code = "";
            codeHash = null;
            changed = ResetSessions();
        }
        if (changed) SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool ResetSessions()
    {
        var changed = sessions.Count != 0;
        sessions.Clear();
        clients.Clear();
        CryptographicOperations.ZeroMemory(attemptKey);
        attemptKey = [];
        return changed;
    }

    public PairingResult Pair(string? submitted, string client)
    {
        PairingResult result;
        bool expired;
        lock (sync)
        {
            var now = clock.GetUtcNow();
            if (!active) return new("pairing-inactive");
            expired = ExpireSessions(now);
            ExpireCode(now);
            result = PairCore(submitted, client, now);
        }
        if (expired || result.Session is not null) SessionsChanged?.Invoke(this, EventArgs.Empty);
        return result;
    }

    private PairingResult PairCore(string? submitted, string client, DateTimeOffset now)
    {
        foreach (var stale in clients.Where(pair => now - pair.Value.Start >= TimeSpan.FromMinutes(1)).Select(pair => pair.Key).ToArray())
            clients.Remove(stale);
        // Per-listener pseudonyms keep the rate limit across code rotation
        // without retaining the requesting address or a stable device identity.
        var bucket = Convert.ToHexString(HMACSHA256.HashData(attemptKey, Encoding.UTF8.GetBytes(client)));
        if (!clients.TryGetValue(bucket, out var window))
        {
            if (clients.Count >= 256) return new("pairing-rate-limit");
            clients[bucket] = window = new(now);
        }
        if (++window.Count > 5) return new("pairing-rate-limit");
        if (codeHash is null) return new("pairing-expired");
        // Eight attempts total per code, across all clients. Code rotation
        // leaves the independent one-minute client windows intact.
        if (++attempts > 8) { codeHash = null; code = ""; state = PairingCodeState.Blocked; return new("pairing-rate-limit"); }
        var normalized = (submitted ?? "").Replace("-", "").Replace(" ", "").ToUpperInvariant();
        var candidate = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        if (normalized.Length != CodeLength || !CryptographicOperations.FixedTimeEquals(candidate, codeHash))
            return new("pairing-invalid");
        if (sessions.Count >= MaxSessions) return new("pairing-rate-limit");
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        sessions.Add(Hash(secret), new(Guid.NewGuid(), now, now, now + SessionLifetime, WebRemoteSessionScope.BrowserReadWrite));
        codeHash = null;
        state = PairingCodeState.Used;
        code = ""; // A successful exchange consumes the code. New device = explicit New code.
        return new(null, secret);
    }

    public bool Authenticate(string? secret)
    {
        lock (sync)
        {
            if (!active || secret is not { Length: 64 } || !secret.All(Uri.IsHexDigit)) return false;
            var key = Hash(secret);
            if (!sessions.TryGetValue(key, out var session)) return false;
            var now = clock.GetUtcNow();
            if (now < session.ExpiresAt)
            {
                if (now > session.LastSeenAt) sessions[key] = session with { LastSeenAt = now };
                return true;
            }
            sessions.Remove(key);
        }
        SessionsChanged?.Invoke(this, EventArgs.Empty);
        return false;
    }

    public void Logout(string? secret)
    {
        bool changed;
        lock (sync) changed = secret is { Length: 64 } && sessions.Remove(Hash(secret));
        if (changed) SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ExpireCode(DateTimeOffset now)
    {
        if (state != PairingCodeState.Available || now < expiresAt) return;
        code = "";
        codeHash = null;
        state = PairingCodeState.Expired;
    }

    private bool ExpireSessions(DateTimeOffset now)
    {
        var expired = sessions.Where(pair => now >= pair.Value.ExpiresAt).Select(pair => pair.Key).ToArray();
        foreach (var key in expired) sessions.Remove(key);
        return expired.Length != 0;
    }

    private void RegenerateCore()
    {
        code = new string(Enumerable.Range(0, CodeLength).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());
        codeHash = SHA256.HashData(Encoding.UTF8.GetBytes(code));
        expiresAt = clock.GetUtcNow() + CodeLifetime;
        attempts = 0;
        state = PairingCodeState.Available;
    }

    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(secret)));
    private sealed class AttemptWindow(DateTimeOffset start) { public DateTimeOffset Start { get; } = start; public int Count; }
}

public enum PairingCodeState { Inactive, Available, Used, Expired, Blocked }
public sealed record PairingCodeSnapshot(string? Code, DateTimeOffset ExpiresAt, PairingCodeState State)
{
    public override string ToString() => $"Pairing code state={State} expires={ExpiresAt:O}";
}
public sealed record PairingResult(string? Error, string? Session = null)
{
    public override string ToString() => $"Pairing result error={Error} paired={Session is not null}";
}

internal enum WebRemoteSessionScope { BrowserReadWrite }
internal sealed record WebRemoteSessionInfo(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset LastSeenAt,
    DateTimeOffset ExpiresAt, WebRemoteSessionScope Scope);
