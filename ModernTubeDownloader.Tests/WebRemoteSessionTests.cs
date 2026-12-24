using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModernTubeDownloader.WebRemote;

namespace ModernTubeDownloader.Tests;

public sealed class WebRemoteSessionTests
{
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan duration) => now += duration;
    }

    private readonly Clock clock = new();
    private readonly WebRemotePairing pairing;

    public WebRemoteSessionTests()
    {
        pairing = new(clock);
        pairing.Start();
    }

    private string Connect(string client)
    {
        pairing.EnsureCode();
        var result = pairing.Pair(pairing.Snapshot.Code, client);
        Assert.Null(result.Error);
        return Assert.IsType<string>(result.Session);
    }

    [Fact]
    public void LocalInventoryContainsOnlyIndependentIdsScopeAndTimes()
    {
        const string address = "192.0.2.55";
        var snapshot = pairing.Snapshot;
        var result = pairing.Pair(snapshot.Code, address);
        var secret = Assert.IsType<string>(result.Session);
        var session = Assert.Single(pairing.Sessions);
        Assert.NotEqual(Guid.Empty, session.Id);
        Assert.Equal(WebRemoteSessionScope.BrowserReadWrite, session.Scope);
        Assert.Equal(clock.GetUtcNow(), session.CreatedAt);
        Assert.Equal(session.CreatedAt, session.LastSeenAt);
        Assert.Equal(session.CreatedAt + WebRemotePairing.SessionLifetime, session.ExpiresAt);
        Assert.False(pairing.Authenticate(session.Id.ToString("N")));
        var row = JsonSerializer.SerializeToElement(session, JsonSerializerOptions.Web);
        Assert.Equal(new[] { "createdAt", "expiresAt", "id", "lastSeenAt", "scope" },
            row.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
        var diagnostic = string.Join(" ", row.GetRawText(), session, snapshot, result);
        Assert.DoesNotContain(address, diagnostic);
        Assert.DoesNotContain(snapshot.Code!, diagnostic);
        Assert.DoesNotContain(secret, diagnostic);
        Assert.DoesNotContain(Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(secret))), diagnostic);
        Assert.True(pairing.Authenticate(secret));
    }

    [Fact]
    public void RevokingOneSessionDoesNotInvalidateOtherSessionsOrAWaitingCode()
    {
        var changes = new List<int>();
        pairing.SessionsChanged += (_, _) => changes.Add(pairing.Sessions.Count);
        var a = Connect("shared-address");
        var original = Assert.Single(pairing.Sessions);
        clock.Advance(TimeSpan.FromMinutes(1));
        var b = Connect("shared-address");
        var current = pairing.Sessions;
        Assert.NotEqual(original.Id, current[0].Id);
        Assert.Equal(original.Id, current[1].Id);
        pairing.Regenerate();
        var code = pairing.Snapshot.Code;
        Assert.True(pairing.Authenticate(a));
        Assert.True(pairing.Authenticate(b));
        Assert.False(pairing.RevokeSession(Guid.Empty));
        Assert.True(pairing.RevokeSession(original.Id));
        Assert.False(pairing.RevokeSession(original.Id));
        Assert.False(pairing.Authenticate(a));
        Assert.True(pairing.Authenticate(b));
        Assert.Equal(current[0].Id, Assert.Single(pairing.Sessions).Id);
        Assert.Equal(code, pairing.Snapshot.Code);
        pairing.Logout(a);
        pairing.Logout(b);
        pairing.Logout(b);
        Assert.Empty(pairing.Sessions);
        Assert.Equal(new[] { 1, 2, 1, 0 }, changes);
    }

    [Fact]
    public void LastSeenIsNonSlidingAndExpiredSessionsCannotReviveAfterClockRollback()
    {
        var secret = Connect("browser");
        var initial = Assert.Single(pairing.Sessions);
        var changes = 0;
        pairing.SessionsChanged += (_, _) => changes++;
        clock.Advance(WebRemotePairing.SessionLifetime - TimeSpan.FromTicks(1));
        Assert.True(pairing.Authenticate(secret));
        var active = Assert.Single(pairing.Sessions);
        Assert.Equal(initial.Id, active.Id);
        Assert.Equal(initial.ExpiresAt, active.ExpiresAt);
        Assert.Equal(clock.GetUtcNow(), active.LastSeenAt);
        Assert.Equal(initial.CreatedAt, initial.LastSeenAt);
        Assert.Equal(0, changes);
        clock.Advance(TimeSpan.FromTicks(1));
        Assert.False(pairing.RevokeSession(initial.Id));
        Assert.Empty(pairing.Sessions);
        clock.Advance(-WebRemotePairing.SessionLifetime);
        Assert.False(pairing.Authenticate(secret));
        Assert.Equal(1, changes);
    }

    [Fact]
    public void FullInventoryRefusesNewSessionsWithoutEvictingAnExistingDevice()
    {
        var secrets = Enumerable.Range(0, WebRemotePairing.MaxSessions).Select(i => Connect($"client-{i}")).ToArray();
        var before = pairing.Sessions;
        Assert.Equal(64, before.Count);
        Assert.Equal(before.Count, before.Select(row => row.Id).Distinct().Count());
        pairing.Regenerate();
        var waiting = pairing.Snapshot.Code;
        Assert.Equal("pairing-rate-limit", pairing.Pair(waiting, "overflow").Error);
        Assert.Equal(before, pairing.Sessions);
        Assert.All(secrets, secret => Assert.True(pairing.Authenticate(secret)));
        Assert.True(pairing.RevokeSession(before[0].Id));
        Assert.NotNull(pairing.Pair(waiting, "overflow").Session);
        Assert.Equal("pairing-expired", pairing.Pair(waiting, "replay").Error);
        Assert.Equal(WebRemotePairing.MaxSessions, pairing.Sessions.Count);
        clock.Advance(WebRemotePairing.SessionLifetime);
        var fresh = Connect("fresh");
        Assert.Single(pairing.Sessions);
        Assert.True(pairing.Authenticate(fresh));
        Assert.All(secrets, secret => Assert.False(pairing.Authenticate(secret)));
    }

    [Fact]
    public void RotationPreservesSessionsAndAttemptBudgetButStopAndRestartRevokeEverything()
    {
        var existing = Connect("old");
        var staleId = Assert.Single(pairing.Sessions).Id;
        pairing.Regenerate();
        for (var index = 0; index < 5; index++)
            Assert.Equal("pairing-invalid", pairing.Pair("wrong", "limited").Error);
        pairing.Regenerate();
        var replacement = pairing.Snapshot.Code;
        Assert.Equal("pairing-rate-limit", pairing.Pair(replacement, "limited").Error);
        Assert.True(pairing.Authenticate(existing));
        clock.Advance(TimeSpan.FromMinutes(1));
        var second = pairing.Pair(replacement, "limited").Session;
        Assert.True(pairing.Authenticate(second));
        pairing.Stop();
        Assert.Empty(pairing.Sessions);
        Assert.False(pairing.RevokeSession(staleId));
        Assert.False(pairing.Authenticate(existing));
        Assert.False(pairing.Authenticate(second));
        Assert.Equal("pairing-inactive", pairing.Pair(replacement, "limited").Error);
        pairing.Start();
        var next = Connect("limited");
        Assert.False(pairing.RevokeSession(staleId));
        Assert.True(pairing.Authenticate(next));
        pairing.Start();
        Assert.False(pairing.Authenticate(next));
        Assert.Empty(pairing.Sessions);
    }

    [Fact]
    public void AnObservedExpiredCodeStaysExpiredAndOnlyOneConcurrentRevocationSucceeds()
    {
        var expired = pairing.Snapshot.Code;
        clock.Advance(WebRemotePairing.CodeLifetime);
        Assert.Equal(PairingCodeState.Expired, pairing.Snapshot.State);
        clock.Advance(-WebRemotePairing.CodeLifetime);
        Assert.Equal("pairing-expired", pairing.Pair(expired, "browser").Error);
        pairing.Regenerate();
        var code = pairing.Snapshot.Code;
        var sessions = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 16, index =>
        {
            if (pairing.Pair(code, $"client-{index}").Session is { } secret) sessions.Add(secret);
        });
        var accepted = Assert.Single(sessions);
        var id = Assert.Single(pairing.Sessions).Id;
        var revoked = 0;
        Parallel.For(0, 16, _ =>
        {
            if (pairing.RevokeSession(id)) Interlocked.Increment(ref revoked);
        });
        Assert.Equal(1, revoked);
        Assert.False(pairing.Authenticate(accepted));
        Assert.Empty(pairing.Sessions);
    }
}
