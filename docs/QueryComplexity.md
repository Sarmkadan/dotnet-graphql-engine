# QueryComplexity

The `QueryComplexity` class holds the result of complexity analysis for a single GraphQL query. It accumulates per-field scores, tracks depth and breadth, derives a `QueryComplexityLevel`, and collects warnings. It lives in `src/Domain/Entities/QueryComplexity.cs` under the namespace `GraphQLEngine.Domain.Entities`.

The class is `sealed public`. The companion enum `QueryComplexityLevel` is defined in the same file.

## Properties

| Property | Type | Default | Description |
|---|---|---|---|
| `Id` | `string` | `Guid.NewGuid().ToString()` | Identifier of this analysis record. |
| `QueryId` | `string` | `string.Empty` | Identifier of the analyzed query. Set by the constructor `QueryComplexity(string queryId)`. |
| `TotalScore` | `int` | `0` | Sum of all scores passed to `RecordFieldComplexity`. |
| `FieldCount` | `int` | `0` | Number of calls to `RecordFieldComplexity`. |
| `MaxDepth` | `int` | `0` | Maximum selection depth. Public setter, not computed by this class. |
| `MaxBreadth` | `int` | `0` | Maximum number of fields at one level. Public setter, not computed by this class. |
| `Level` | `QueryComplexityLevel` | `Low` | Current level. Changes only when `CalculateLevel()` is called. |
| `AnalyzedAt` | `DateTime` | `DateTime.UtcNow` | Time the record was created. |
| `FieldComplexities` | `IReadOnlyDictionary<string, int>` | empty | Score per field name. Read-only view of the internal dictionary. |
| `Warnings` | `IReadOnlyList<string>` | empty | Warnings added via `AddWarning`. Read-only view of the internal list. |

## Constructors

### `public QueryComplexity()`

Parameterless constructor. `QueryId` stays `string.Empty`.

### `public QueryComplexity(string queryId)`

Sets `QueryId`. Throws `ArgumentNullException` if `queryId` is `null`.

## Methods

### `void RecordFieldComplexity(string fieldName, int complexity)`

Records the score of one field.

- Adds `complexity` to `TotalScore` and increments `FieldCount`.
- Stores the score in `FieldComplexities[fieldName]`. A repeated name overwrites the stored score, but `TotalScore` and `FieldCount` still grow.
- Throws `ArgumentException` if `fieldName` is `null` or empty.
- Throws `ArgumentException` if `complexity` is negative.

### `void AddWarning(string warning)`

Appends a warning. `null` or empty strings are ignored silently.

### `bool IsAcceptable(int maxScore = 5000)`

Returns `true` when `TotalScore <= maxScore` and `Level != Critical`.

Because `Critical` starts at a score above 2000 (see the table below), the `Level` check caps the effective limit at 2000 even when `maxScore` is larger. `Level` is not recalculated here, so call `CalculateLevel()` first if the score may have changed.

### `void CalculateLevel()`

Sets `Level` from `TotalScore` using the thresholds below.

### `IEnumerable<KeyValuePair<string, int>> GetTopComplexFields(int count = 5)`

Returns up to `count` entries from `FieldComplexities`, sorted by score in descending order. The result is lazy.

### `string GetReport()`

Returns a plain-text report with the query ID, total score, level, field count, max depth, max breadth, warnings, and the top 10 complex fields. Warnings and fields are listed only when present.

### `void Reset()`

Clears `TotalScore`, `FieldCount`, `MaxDepth`, `MaxBreadth`, `Level` (set to `Low`), the field-score dictionary, and the warnings list. It does not change `Id`, `QueryId`, or `AnalyzedAt`.

## Complexity levels

`QueryComplexityLevel` is an enum with these values:

| Level | Value | Total score range |
|---|---|---|
| `Low` | 0 | 0 to 100 |
| `Medium` | 1 | 101 to 500 |
| `High` | 2 | 501 to 2000 |
| `Critical` | 3 | above 2000 |

`CalculateLevel()` applies these ranges with inclusive upper bounds. A score of exactly 100 is `Low`, and 101 is `Medium`.

## Usage

```csharp
var complexity = new QueryComplexity("query-42");

complexity.RecordFieldComplexity("user", 10);
complexity.RecordFieldComplexity("posts", 40);
complexity.MaxDepth = 3;
complexity.MaxBreadth = 2;

complexity.CalculateLevel();

if (!complexity.IsAcceptable())
{
    complexity.AddWarning("Query exceeds the allowed complexity.");
}

foreach (var (field, score) in complexity.GetTopComplexFields(3))
{
    Console.WriteLine($"{field}: {score}");
}

Console.WriteLine(complexity.GetReport());
```

## Notes

- `RecordFieldComplexity` does not update `Level`. Call `CalculateLevel()` after recording fields.
- `MaxDepth` and `MaxBreadth` are not calculated by this class. The caller must set them.
- Recording the same field name twice adds both scores to `TotalScore`, but `FieldComplexities` keeps only the last value.
