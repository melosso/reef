using System.Collections.Concurrent;
using Reef.Core.Models;
using Serilog;

namespace Reef.Core.Security;

/// <summary>
/// Limits failed sign-ins per address and account.
/// </summary>
public sealed class LoginThrottle(TimeProvider time)
{
    public const int MaxAccountFailures = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Lockout = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, LoginFailures> _failures = new();
    private DateTimeOffset _lastPrune = DateTimeOffset.MinValue;

    public bool IsLocked(string address, string username) =>
        _failures.TryGetValue(AccountKey(address, username), out var entry) && entry.LockedUntil > time.GetUtcNow();

    public void RecordFailure(string address, string username)
    {
        var now = time.GetUtcNow();
        Prune(now);
        Count(AccountKey(address, username), now);
    }

    public void RecordSuccess(string address, string username) => _failures.TryRemove(AccountKey(address, username), out _);

    private void Count(string key, DateTimeOffset now)
    {
        var entry = _failures.AddOrUpdate(key,
            _ => new LoginFailures(1, now, null),
            (_, current) => current.WindowStart + Window < now && current.LockedUntil is null
                ? new LoginFailures(1, now, null)
                : current with { Count = current.Count + 1 });

        if (entry.Count < MaxAccountFailures || entry.LockedUntil > now) return;
        _failures[key] = entry with { LockedUntil = now + Lockout };
        Log.Warning("Sign-in locked for one account from {Address} after {Count} failed attempts", key[..key.IndexOf('|')], entry.Count);
    }

    private void Prune(DateTimeOffset now)
    {
        if (now - _lastPrune < Window) return;
        _lastPrune = now;
        foreach (var (key, entry) in _failures)
            if (entry.LockedUntil is { } until ? until < now : entry.WindowStart + Window < now)
                _failures.TryRemove(key, out _);
    }

    // Long names share a key to bound memory
    private static string AccountKey(string address, string username)
    {
        var name = username.Trim();
        return $"{address}|{(name.Length > 254 ? name[..254] : name).ToLowerInvariant()}";
    }
}
