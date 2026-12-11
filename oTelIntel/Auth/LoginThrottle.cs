using System.Collections.Concurrent;

namespace oTelIntel.Auth;

public interface ILoginThrottle
{
    /// <summary>True if this key is currently in a backoff window after too many failures.</summary>
    bool IsBlocked(string key);

    /// <summary>Records a failed attempt; trips a backoff window once the threshold is reached.</summary>
    void RecordFailure(string key);

    /// <summary>Clears all failure state for a key (call on a successful login).</summary>
    void Reset(string key);
}

/// <summary>
/// Minimal in-memory brute-force throttle keyed by client IP. After
/// <see cref="MaxFailures"/> consecutive failures a short <see cref="BlockDuration"/> backoff applies.
/// In-memory is acceptable for a single-operator tool — it is not a distributed lockout and resets
/// on restart. Time is taken from an injectable <see cref="TimeProvider"/> for testability.
/// </summary>
public sealed class LoginThrottle(TimeProvider? timeProvider = null) : ILoginThrottle
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan BlockDuration = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Entry> _entries = new();

    private sealed class Entry
    {
        public int Failures;
        public DateTimeOffset? BlockedUntil;
    }

    public bool IsBlocked(string key)
    {
        if (!_entries.TryGetValue(key, out var entry) || entry.BlockedUntil is null)
            return false;

        if (entry.BlockedUntil > _time.GetUtcNow())
            return true;

        // Block window has elapsed — clear it.
        lock (entry)
        {
            entry.BlockedUntil = null;
            entry.Failures = 0;
        }
        return false;
    }

    public void RecordFailure(string key)
    {
        var entry = _entries.GetOrAdd(key, _ => new Entry());
        lock (entry)
        {
            entry.Failures++;
            if (entry.Failures >= MaxFailures)
            {
                entry.BlockedUntil = _time.GetUtcNow().Add(BlockDuration);
                entry.Failures = 0;
            }
        }
    }

    public void Reset(string key) => _entries.TryRemove(key, out _);
}
