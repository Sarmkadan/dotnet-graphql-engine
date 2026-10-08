# DistributedCacheService

An in-memory cache with per-entry TTL, stampede protection for factory-based lookups, pattern-based invalidation, hit/miss statistics, and a background cleanup timer. Despite the name, it does not talk to any external store: all data lives in the process. The class is `sealed` and implements `IDisposable`.

Source: `src/Services/Caching/DistributedCacheService.cs`

## Types in this file

- `DistributedCacheService` - the cache itself.
- `CacheEntry` - a stored value with metadata (`Key`, `Value`, `CreatedAt`, `ExpiresAt`, `LastAccessedAt`, `AccessCount`). Computed properties: `IsExpired` (true when `UtcNow > ExpiresAt`) and `Age`.
- `CacheOptions` - configuration (see below).
- `CacheStatistics` - the snapshot returned by `GetStatistics()`.

## Constructor

```csharp
public DistributedCacheService(ILogger<DistributedCacheService> logger, CacheOptions? options = null)
```

- `logger` - required; throws `ArgumentNullException` if `null`.
- `options` - optional; defaults to `new CacheOptions()`.
- If `options.EnableCleanup` is `true`, a `System.Threading.Timer` is started. Its first run is after `CleanupIntervalMinutes`, then repeats at the same interval. It removes expired entries.

### `CacheOptions`

| Property | Default | Effect |
|---|---|---|
| `DefaultTTLMinutes` | `30` | TTL used by `Set` and `GetOrSet*` when no `expiration` is passed. |
| `MaxEntriesBeforeCleanup` | `10000` | Declared but **not read anywhere in this class**. It has no effect. |
| `EnableCleanup` | `true` | Starts the background cleanup timer. |
| `CleanupIntervalMinutes` | `15` | Period of the cleanup timer. |

## Methods

### `T? Get<T>(string key)`

Returns the cached value, or `default` if the key is missing, null or whitespace, or the entry has expired.

- An expired entry is removed on read.
- A hit updates `LastAccessedAt`, increments the entry's `AccessCount`, and increments the global hit counter.
- A miss (absent or expired) increments the global miss counter.
- Value is cast with `(T?)entry.Value`. Requesting the wrong type throws `InvalidCastException`.

### `void Set<T>(string key, T? value, TimeSpan? expiration = null)`

Stores or replaces the entry. The TTL is `expiration` if given, otherwise `DefaultTTLMinutes`. Replacing an entry resets its `AccessCount` to `0`. A null or whitespace key is silently ignored.

### `T? GetOrSet<T>(string key, Func<T?> factory, TimeSpan? expiration = null)`

Synchronous get-or-compute.

1. Returns the cached value if `Get<T>` gives a non-null result.
2. Otherwise runs `factory` on `Task.Run`, coalesced per key through `_pendingOperations`, so concurrent callers for the same key share one factory call.
3. Blocks on `.Result`, calls `Set`, and removes the pending entry.

Blocking on `.Result` inside a synchronous API can deadlock under a synchronization context. Prefer `GetOrSetAsync` where possible.

### `Task<T?> GetOrSetAsync<T>(string key, Func<Task<T?>> factory, TimeSpan? expiration = null)`

Async version of `GetOrSet`. It has the same flow, with the factory's task shared through `_pendingOperations`. The stored result is written with `Set`, then the pending entry is removed.

Note: `Get<T>` returns `default` for a cached `null`, so a factory that legitimately returns `null` is re-invoked on every call.

### `bool Remove(string key)`

Removes one key. Returns `true` if it was present. Null or whitespace keys return `false`.

### `int RemovePattern(string pattern)`

Removes every key matching the regular expression `pattern` (`Regex.IsMatch`, unanchored). Returns the number removed. It creates a new `Regex` on each call and does not use `RegexOptions.Compiled`. An invalid pattern throws `ArgumentException`.

### `void Clear()`

Removes all entries. Hit and miss counters are not reset.

### `bool Exists(string key)`

Returns `true` if the key is present and not expired. Expired entries are removed on check. Null or whitespace keys return `false`.

### `CacheStatistics GetStatistics()`

Returns a snapshot:

- `TotalEntries` - `_cache.Count`, including expired entries not yet cleaned up.
- `TotalHits`, `TotalMisses` - cumulative counters since construction (or since the last reset, which never happens).
- `HitRate` - `hits / (hits + misses)`, or `0` when there have been no lookups.
- `AverageAccessCount` - average `AccessCount` across entries, or `0` when empty.

### `void SetExpiration(string key, TimeSpan expiration)`

Sets `ExpiresAt = UtcNow + expiration` on an existing entry. Does nothing if the key is absent. It does not check whether the entry was already expired.

### `TimeSpan? GetTimeToLive(string key)`

Returns the remaining time until `ExpiresAt`. Returns `null` if the key is absent or expired. The remaining time can be negative in the narrow window between expiry and removal.

### `void Dispose()`

Disposes the cleanup timer. It does not clear the cache.

## Expiry and cleanup

- Expiry is checked lazily on `Get` and `Exists`, and in bulk by the timer.
- Expired entries that are never read stay in memory until the timer runs (when `EnableCleanup` is `true`). With cleanup disabled they stay until `Remove`, `Clear`, or an overwrite.
- The timer callback catches and logs all exceptions, so it does not crash the process.

## Logging

| Level | Event |
|---|---|
| Debug | Hit, miss, expired miss, set (with TTL seconds), removal, expiration update, cleanup count |
| Information | `RemovePattern` (pattern and count), `Clear` |
| Error | Exception during timer cleanup |

## Known limitations

These describe the current code. They are documented here, not changed.

- **Failed factories stay cached as faulted.** In `GetOrSet` and `GetOrSetAsync`, `_pendingOperations.TryRemove` runs only after a successful await. If the factory throws, the faulted `Lazy` stays in `_pendingOperations`, and every later call for that key rethrows the same exception until the process restarts or the key is removed another way.
- **Hit and miss counters are not thread-safe.** `_hits++` and `_misses++` are plain increments on a `long` field, not `Interlocked`. Under concurrency, counts can be lost. `AccessCount` has the same issue.
- **`MaxEntriesBeforeCleanup` is unused.** The cache has no size limit, so memory grows with the number of distinct keys until entries expire and cleanup runs (or they are removed).
- **`RemovePattern` is not atomic.** It snapshots keys, then removes them one by one. Keys added in between are not matched.
- **`Set` replaces the `CacheEntry` object** through `AddOrUpdate`, so a `GetTimeToLive` or `SetExpiration` call racing with a `Set` may act on the old entry.
- **Name vs. behavior.** Nothing is distributed. Multiple instances or processes do not share entries.

## Usage

```csharp
var options = new CacheOptions { DefaultTTLMinutes = 10, CleanupIntervalMinutes = 5 };
using var cache = new DistributedCacheService(logger, options);

cache.Set("menu:v1", menu);

var user = await cache.GetOrSetAsync(
    $"user:{id}",
    () => userRepository.LoadAsync(id),
    TimeSpan.FromMinutes(5));

cache.RemovePattern("^user:");

var stats = cache.GetStatistics();
Console.WriteLine($"Hit rate: {stats.HitRate:P1}");
```
