# GraphQLSchema

`GraphQLSchema` is the domain entity that represents a complete GraphQL schema: its name, its root operation types (Query, Mutation, Subscription), the named types it registers, and the directives it declares. It lives in `src/Domain/Entities/GraphQLSchema.cs` under the namespace `GraphQLEngine.Domain.Entities`.

The class is `sealed`. It has no base class and no interface.

## Properties

| Property | Type | Default | Description |
|---|---|---|---|
| `Id` | `string` | `Guid.NewGuid().ToString()` | Unique identifier, generated on construction. Settable. |
| `Name` | `string` | `string.Empty` | Schema name. Required by `Validate`. |
| `Description` | `string?` | `null` | Optional human-readable description. |
| `QueryType` | `GraphQLType?` | `null` | Root Query type. Required by `Validate`. |
| `MutationType` | `GraphQLType?` | `null` | Root Mutation type. Optional. |
| `SubscriptionType` | `GraphQLType?` | `null` | Root Subscription type. Optional. |
| `CreatedAt` | `DateTime` | `DateTime.UtcNow` | Creation timestamp (UTC). Settable. |
| `UpdatedAt` | `DateTime` | `DateTime.UtcNow` | Last modification timestamp (UTC). Updated by mutating methods. |
| `Version` | `int` | `1` | Schema version. Incremented by `IncrementVersion`. |
| `Types` | `IReadOnlyDictionary<string, GraphQLType>` | empty | Read-only view of registered types, keyed by type name. |
| `Directives` | `IReadOnlyList<string>` | empty | Read-only view of declared directive names. |

`Types` and `Directives` are backed by private collections (`_types`, `_directives`). Callers cannot modify them directly. Use `AddType`, `RemoveType`, and `AddDirective`.

## Constructors

### `GraphQLSchema()`

Creates an empty schema. `Name` stays `string.Empty` until set. The schema is not valid until a name and a Query type are provided.

### `GraphQLSchema(string name)`

Creates a schema with the given name.

- **Throws**: `ArgumentNullException` if `name` is `null`.

## Methods

### `void AddType(GraphQLType type)`

Registers a type under `type.Name`. If a type with the same name already exists, it is replaced. Sets `UpdatedAt`.

- **Throws**: `ArgumentNullException` if `type` is `null`.
- **Throws**: `ArgumentException` if `type.Name` is `null` or empty.

Adding a type does not set `QueryType`, `MutationType`, or `SubscriptionType`. Those are plain properties and must be assigned separately.

### `bool RemoveType(string typeName)`

Removes the type with the given name. Returns `true` if a type was removed, `false` otherwise. Sets `UpdatedAt` only when a removal happens.

- Returns `false` without throwing if `typeName` is `null` or empty.
- Does not clear `QueryType`, `MutationType`, or `SubscriptionType` if they reference the removed type.

### `GraphQLType? GetType(string typeName)`

Returns the registered type with the given name, or `null` if none exists.

Note: the name matches `object.GetType()`. This is a separate overload with a `string` parameter, so it compiles, but calls must pass a type name.

### `bool HasType(string typeName)`

Returns `true` if a type with the given name is registered.

### `IEnumerable<GraphQLType> GetScalarTypes()`
### `IEnumerable<GraphQLType> GetObjectTypes()`
### `IEnumerable<GraphQLType> GetInterfaceTypes()`
### `IEnumerable<GraphQLType> GetEnumTypes()`

Return the registered types whose `Kind` is `Scalar`, `Object`, `Interface`, or `Enum` respectively. Each result is a lazy LINQ query over the current registrations. Enumerate it again after further changes to see updated results.

Union, input, and other kinds have no dedicated getter. They are still stored and found through `Types` and `GetType`.

### `void AddDirective(string directiveName)`

Declares a directive by name. Duplicate names are ignored, so the call is idempotent. Does not set `UpdatedAt`.

- **Throws**: `ArgumentException` if `directiveName` is `null` or empty.

### `bool Validate(out List<string> errors)`

Validates the schema and returns `true` when no errors are found. `errors` is always set to a new list, even on success.

The method checks:

1. `Name` is not null, empty, or whitespace. Error: `Schema name is required`.
2. `QueryType` is not `null`. Error: `Schema must have a Query root type`.
3. If `QueryType` is set, its own `Validate` runs. Its errors are prefixed with `Query type error: `.
4. If `MutationType` is set, its own `Validate` runs. Errors are prefixed with `Mutation type error: `.
5. If `SubscriptionType` is set, its own `Validate` runs. Errors are prefixed with `Subscription type error: `.
6. Every type in the registry is validated. Errors are prefixed with `Type '<name>' error: `.

Root types are validated twice when they are also registered in `Types`. Their errors then appear under both prefixes.

`Validate` does not check that the root types are registered in `Types`. It also does not check that root types are of kind `Object`.

### `void IncrementVersion()`

Increments `Version` by 1 and sets `UpdatedAt`.

### `string GetSummary()`

Returns a one-line description in this format:

```
Schema '<Name>' v<Version>: <N> types, <O> objects, <S> scalars, <I> interfaces, <E> enums
```

Counts come from the registry. Unions and input types are included in the total `N` but not in the per-kind counts.

## Invariants and behavior notes

- **Id.** Generated as a GUID string on construction. It is not checked for uniqueness or format. The setter accepts any string, including empty.
- **Registry keys.** `_types` is keyed by `GraphQLType.Name`. The key is taken at insertion time. If a type's `Name` changes after `AddType`, the dictionary key and `type.Name` diverge. `GetType`, `HasType`, and `RemoveType` use the key, not the current `Name`.
- **Replacement.** `AddType` with an existing name overwrites the entry silently. The previous instance is not validated or removed from the root properties.
- **Timestamps.** `UpdatedAt` changes on `AddType` (always), `RemoveType` (only on success), and `IncrementVersion`. It does not change when `Name`, `Description`, the root types, or the directives are assigned directly, because those are plain setters.
- **Version.** Starts at `1`. Only `IncrementVersion` changes it. The setter is public, so it can be set directly without touching `UpdatedAt`.
- **Directives.** Stored in insertion order. Names are compared with default string equality, which is case-sensitive.
- **Collections are not defensive copies.** `Types` and `Directives` return read-only wrappers over live collections. A wrapper reflects later changes to the schema, and it does not freeze a snapshot.
- **Thread safety.** None. The entity uses plain `Dictionary` and `List` with no locking.
- **Null handling.** The project uses `#nullable enable`. `Name` and `Id` are non-nullable and default to non-empty values, but the parameterless constructor and the `Name` setter do not block assigning an empty name.
