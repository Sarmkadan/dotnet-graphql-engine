# LruCacheStore

`LruCacheStore<TKey, TValue>` is the default `ICacheStore<TKey, TValue>` implementation in `dotnet-graphql-engine`. It holds a bounded number of entries, evicts the least recently used entry when full, and optionally expires entries after a fixed time-to-live (TTL). It is used for the persisted-query hash index (`PersistedQueryService`) and the query-analysis cache (`QueryAnalysisService`).

Source: `src/Services/Caching/LruCacheStore.cs`

## Eviction policy

**Strict LRU by capacity.** The store keeps a recency list. Every successful read (`TryGet`, `GetOrAdd` on a hit) and every overwrite (`Set` on an existing key) moves the entry to the front (most recently used). Entries are removed from the back.

- Eviction runs only when a **new** key is inserted (`Set` or a `GetOrAdd` miss) and the store already holds `MaxEntries` entries. The loop removes the least recently used entry until there is room.
- Overwriting an existing key never evicts anything; it only refreshes the value, the write timestamp and the recency position.
- `MaxEntries` is a hard upper bound on the number of stored entries. This is the protection against attacker-controlled keys (for example, unlimited unique persisted-query hashes) growing memory without limit.

**Optional TTL, measured from write time.** When a `timeToLive` is passed to the constructor, each entry records the UTC time it was last written. An entry is expired when `now - writtenAt > timeToLive`.

- Reads do **not** extend the lifetime. An entry written at T expires at T + TTL, even if it is read constantly. Only an overwrite (`Set` on the same key) resets the timestamp.
- Expiry is checked lazily. An expired entry is removed when it is accessed through `TryGet` (and therefore through `GetOrAdd`). It is also skipped by `Snapshot()`.
- There is no background timer. Expired entries that are never accessed stay in memory until they are touched, evicted by capacity pressure, removed with `Remove`/`Clear`, or swept by `RemoveExpired()`.
- With no TTL (`null`), expiry is disabled and `RemoveExpired()` returns `0`.

**Concurrency.** All operations take a single internal lock. Operations are O(1) (dictionary lookup plus linked-list splice), with the exception of `Snapshot()` and `RemoveExpired()`, which are O(n).

## Constructor

```csharp
public LruCacheStore(
    int maxEntries,
    TimeSpan? timeToLive = null,
    IEqualityComparer<TKey>? keyComparer = null)
```

| Parameter | Description |
|---|---|
| `maxEntries` | Maximum number of retained entries. Must be greater than zero. |
| `timeToLive` | Optional entry lifetime measured from the last write. `null` disables expiry. If provided, must be greater than zero. |
| `keyComparer` | Optional equality comparer used by the underlying dictionary. `null` uses the default comparer. |

**Throws** `ArgumentOutOfRangeException` when `maxEntries` is zero or negative, or when `timeToLive` is provided and is zero or negative.

`TKey` must be non-nullable (`where TKey : notnull`).

## Members

### `int MaxEntries { get; }`
The configured capacity passed to the constructor.

### `int Count { get; }`
The number of entries currently held in the internal dictionary. Under lock.

Note: this count includes expired entries that have not yet been removed by a read or by `RemoveExpired()`. It is therefore not always the number of live entries, which is what the `ICacheStore` interface documentation describes.

### `bool TryGet(TKey key, out TValue value)`
Looks up `key`. On a live hit, moves the entry to the most recently used position and returns `true` with the value. On a miss, or when the entry has expired (in which case it is removed), returns `false` with `default` as the value.

**Throws** `ArgumentNullException` when `key` is `null`.

### `void Set(TKey key, TValue value)`
Adds or replaces the entry for `key`.

- If the key exists, the value is replaced, the write timestamp is reset, and the entry becomes most recently used. No eviction occurs.
- If the key is new, least recently used entries are evicted as needed to make room (expired entries are not preferred; see *Eviction policy*), then the entry is inserted at the most recently used position.

**Throws** `ArgumentNullException` when `key` is `null`.

### `TValue GetOrAdd(TKey key, Func<TKey, TValue> valueFactory)`
Returns the live cached value for `key`. On a miss, calls `valueFactory(key)`, stores the result with `Set`, and returns it.

The factory runs **outside** the lock, so a slow factory does not block other callers. Consequences:

- Two concurrent callers that miss on the same key can both invoke the factory. The second `Set` overwrites the first. Callers still receive a value, but the factory is not guaranteed to run once per key. The factory should therefore be side-effect free, or the values it produces should be interchangeable.
- The check and the insert are two separate lock acquisitions, so the operation is not atomic as a whole.

**Throws** `ArgumentNullException` when `key` or `valueFactory` is `null`.

### `bool Remove(TKey key)`
Removes the entry for `key`. Returns `true` if an entry was removed, `false` if the key was not present. Does not check expiry.

**Throws** `ArgumentNullException` when `key` is `null`.

### `void Clear()`
Removes all entries.

### `int RemoveExpired()`
Walks the recency list from least to most recently used and removes every expired entry. Returns the number of entries removed. Returns `0` immediately when no TTL is configured.

This is the only bulk sweep. The store does not call it automatically, so callers that need to reclaim memory from entries that are never read again must invoke it themselves. It is O(n) and holds the lock for the full walk.

This method is not part of `ICacheStore<TKey, TValue>`. It is available only on the concrete type.

### `IReadOnlyCollection<TValue> Snapshot()`
Returns a copy of the values currently held, excluding expired entries. Expired entries are skipped but not removed. The result is a point-in-time copy intended for statistics and reporting. Later mutations of the store are not reflected in it.

Order is the dictionary's enumeration order, not recency order.

## Usage

```csharp
// Bounded, no expiry
var index = new LruCacheStore<string, PersistedQuery>(maxEntries: 1000);

// Bounded, entries expire 10 minutes after they were written
var analyses = new LruCacheStore<string, QueryComplexity>(
    maxEntries: 500,
    timeToLive: TimeSpan.FromMinutes(10));

if (!analyses.TryGet(queryText, out var complexity))
{
    complexity = Analyze(queryText);
    analyses.Set(queryText, complexity);
}

// Or, equivalently for a pure, cheap computation:
var complexity2 = analyses.GetOrAdd(queryText, Analyze);
```

## Behavior summary

| Situation | Result |
|---|---|
| `Set` a new key when full | Least recently used entry is evicted |
| `Set` an existing key when full | Value replaced, no eviction |
| `TryGet` a live key | Hit; entry becomes most recently used; lifetime not extended |
| `TryGet` an expired key | Miss; entry is removed |
| `GetOrAdd` concurrently on the same missing key | Factory may run more than once; last write wins |
| `Count` with expired, unread entries present | Includes those entries |
| `Snapshot` with expired entries | Excludes them; does not remove them |
| `RemoveExpired` without TTL | Returns `0` |
| Null key on any keyed operation | `ArgumentNullException` |
