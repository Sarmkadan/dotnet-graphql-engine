# CacheKeyBuilder

`CacheKeyBuilder` (`src/Services/Caching/CacheKeyBuilder.cs`, namespace `GraphQLEngine.Services.Caching`) generates the string keys used to store and look up cached data: parsed/compiled schema metadata, query results, execution results, metadata, rate-limit counters and request contexts. It is a sealed class with static factory-style helpers and an instance mode that prepends a per-tenant namespace, so several engine instances can share one cache backend (for example Redis) without key collisions.

It holds no state beyond the optional namespace string. It does not talk to a cache store; it only produces keys and validates or inspects them.

## Usage

```csharp
// Static, no namespace
string key = CacheKeyBuilder.BuildQueryKey("catalog", query, variables);

// Instance, per-tenant namespace
var builder = CacheKeyBuilder.WithNamespace("tenant-a:");
string nsKey = builder.BuildQueryKeyNs("catalog", query, variables);
// => "tenant-a:gql:query:catalog:<sha256>:vars:<sha256>"
```

Constructor: `new CacheKeyBuilder(string ns = "")`. A `null` value is normalized to `""`. `WithNamespace(ns)` is a shortcut for the constructor.

## Key generation strategy

### Prefixes

Keys are built from a small set of fixed prefixes, so the key type can be recognized from the string alone:

| Prefix | Used for |
|---|---|
| `gql:query:` | Query keys |
| `gql:schema:` | Schema and type keys |
| `gql:exec:` | Execution result keys |
| `gql:meta:` | Metadata keys |
| `ratelimit:` | Rate-limit keys (no `gql:` prefix) |
| `ctx:` | Request-context keys (no `gql:` prefix) |

Segments are separated by `:`. Caller-supplied values (schema names, type names, identifiers) are inserted as-is, so they must not contain `:` if you rely on `ExtractSchemaName`.

### Query keys: `BuildQueryKey`

Format:

```
gql:query:{schemaName}:{sha256(normalizedQuery)}
gql:query:{schemaName}:{sha256(normalizedQuery)}:vars:{sha256(variablesJson)}   // only when variables are non-empty
```

Steps:

1. `schemaName` and `query` must not be null, empty or whitespace. Otherwise `ArgumentException` is thrown.
2. The query is normalized (`NormalizeQuery`):
   - every run of whitespace (`\s+`) is replaced by a single space;
   - `#...` comments are removed (regex `#.*$`);
   - the result is trimmed.
3. The normalized text is hashed with SHA-256 and rendered as lowercase hex. Queries that differ only in whitespace hash to the same key.
4. If `variables` is non-null and non-empty, the variables are serialized with `System.Text.Json` after sorting top-level entries by key, and that JSON is hashed the same way. The `:vars:` suffix is appended. Omitting variables and passing an empty dictionary give the same key.

Known limitation: whitespace is collapsed before comments are removed, so the newlines that terminate a `#` comment are already gone. A `#` therefore removes everything after it to the end of the whole query. A `#` inside a string literal is also stripped, so two queries that differ only after such a `#` produce the same key. Keep this in mind when relying on query keys for correctness.

### Schema keys

| Method | Format |
|---|---|
| `BuildSchemaKey(schema)` | `gql:schema:{schema}` |
| `BuildSchemaTypesKey(schema)` | `gql:schema:{schema}:types` |
| `BuildTypeKey(schema, type)` | `gql:schema:{schema}:type:{type}` |

`BuildSchemaKey` and `BuildTypeKey` throw `ArgumentException` on empty or whitespace input. `BuildSchemaTypesKey` does not validate its argument.

### Execution keys: `BuildExecutionKey`

Format: `gql:exec:{operationId}:{operationName or "anonymous"}`. `operationId` is required. A null `operationName` becomes `"anonymous"`.

### Metadata keys: `BuildMetadataKey`

Format: `gql:meta:{metaType}:{identifier}`. Both arguments are required.

### Rate-limit keys: `BuildRateLimitKey`

Format: `ratelimit:{clientId}:{endpoint}`. `clientId` is required. `endpoint` is not validated.

### Context keys: `BuildContextKey`

Format: `ctx:{sha256("{userId}:{operationId}")}`. A null, empty or whitespace `userId` is replaced by `"anonymous"`, so anonymous contexts for the same operation share one key. The hash keeps the key short and avoids leaking user IDs into the key.

### Namespaced variants

Each static builder has an instance counterpart with an `Ns` suffix (`BuildQueryKeyNs`, `BuildSchemaKeyNs`, `BuildSchemaTypesKeyNs`, `BuildTypeKeyNs`, `BuildExecutionKeyNs`, `BuildMetadataKeyNs`, `BuildRateLimitKeyNs`). It returns `namespace + <static key>`. The namespace is concatenated verbatim, so include the separator yourself (`"tenant-a:"`, not `"tenant-a"`).

The static methods never add a namespace. Use the instance methods in any multi-tenant setup. Mixing the two for the same data gives keys that are not found by each other.

### Pattern keys: `BuildPatternKey`

Builds a regular expression for wildcard invalidation:

- `BuildPatternKey(prefix)` returns `^{prefix}.*`.
- `BuildPatternKey(prefix, pattern)` returns `^{prefix}{Regex.Escape(pattern)}.*`.

Only `pattern` is escaped. `prefix` is inserted as a raw regex fragment, so it must not contain regex metacharacters (for example `.` or `+`) unless that is intended.

## Helper methods

- **`ExtractSchemaName(key)`**: splits the key on `:` and returns segment index 2. This works for `gql:query:{schema}:...` and `gql:schema:{schema}...` keys. For `gql:exec:...` keys it returns the operation ID, and for `ratelimit:` keys the client ID. It returns `null` for null/empty input or when there are fewer than three segments. It does not work with a namespace prefix (`tenant-a:gql:...` returns the wrong segment) and returns the wrong value if the schema name contains `:`.
- **`GetKeyType(key)`**: classifies a key as `query`, `schema`, `execution`, `metadata`, `ratelimit`, `context` or `unknown` by `StartsWith` against the prefixes above. It returns `null` for null/empty input. Namespaced keys are reported as `unknown`.
- **`IsValidKey(key)`**: `true` when the key is non-empty, at most 512 characters, and matches `^[a-zA-Z0-9:_\-]+$`. Dots, spaces and other punctuation are rejected. Generated query keys always pass this check when the schema name does (they contain only hex digits and `:`).
- **`MatchesPattern(key, pattern)`**: runs `Regex.IsMatch(key, pattern)`. Returns `false` for empty arguments or an invalid pattern, without throwing. It compiles the regex on every call.

## Design notes

- **Hashing, not raw text.** Long GraphQL documents and variable payloads would make keys large and expensive to compare. A SHA-256 digest keeps every key a fixed size.
- **Normalization is deliberately shallow.** Only whitespace and comments are normalized. Reordering fields or arguments changes the key. Operation-level equivalence is out of scope.
- **Sorted variables.** Only top-level variable names are sorted. Nested objects keep their insertion order, so logically equal nested payloads built in a different order produce different keys.
- **Validation at the edge.** Builders that would produce ambiguous keys (empty schema, type, identifier or client) throw. Context and execution keys are more lenient, as documented above.
