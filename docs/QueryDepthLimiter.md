# QueryDepthLimiter

A cheap, engine-level gate that rejects GraphQL documents nested deeper than a configured limit. It runs on the raw query string before execution, so no parsing or schema work is needed.

Source: `src/Middleware/QueryDepthLimiter.cs`

## Purpose

Deeply nested queries can consume disproportionate CPU and memory. `QueryDepthLimiter` provides a fast first check: if the nesting depth of the submitted document exceeds `MaxDepth`, the query is rejected with a human-readable error before the executor runs it.

It is a textual check, not a full validation. It does not check fields, types, or arguments, and it does not replace the complexity analysis in `QueryAnalysis`.

## Types

### `QueryDepthLimiter`

```csharp
public sealed class QueryDepthLimiter
{
    public QueryDepthLimiter(
        ILogger<QueryDepthLimiter> logger,
        QueryDepthLimiterOptions? options = null);

    public DepthCheckResult Check(string query);
}
```

- **`logger`**: Required. Throws `ArgumentNullException` if `null`. Depth is logged at `Debug` level, and rejections are logged at `Warning` level.
- **`options`**: Optional. If `null`, a new `QueryDepthLimiterOptions` with default values is used.
- **`Check(string query)`**: Measures the depth of `query` and returns a `DepthCheckResult`. See [Depth measurement](#depth-measurement) and [Result](#depthcheckresult).

### `QueryDepthLimiterOptions`

| Property   | Type  | Default                                              | Description                                                                                  |
|------------|-------|------------------------------------------------------|----------------------------------------------------------------------------------------------|
| `MaxDepth` | `int` | `GraphQLConstants.DefaultMaxQueryDepth` (`10`)       | Maximum allowed depth. Queries with a measured depth **strictly greater** than this are rejected. |

The default value comes from `GraphQLConstants.DefaultMaxQueryDepth` in `src/Common/Constants/GraphQLConstants.cs`.

### `DepthCheckResult`

| Member         | Type      | Description                                                                                          |
|----------------|-----------|------------------------------------------------------------------------------------------------------|
| `Allowed`      | `bool`    | `true` when `Depth <= MaxDepth`.                                                                     |
| `Depth`        | `int`     | Measured nesting depth of the query. `0` for empty or whitespace-only input.                         |
| `MaxDepth`     | `int`     | The limit in effect at the time of the check.                                                        |
| `ErrorMessage` | `string?` | Rejection reason. `null` when the query is allowed.                                                  |
| `ToErrorJson()`| `string?` | Returns a GraphQL-style error body, for example `{"errors":[{"message":"Query depth 15 exceeds maximum of 10"}]}`. Returns `null` when the query is allowed. |

## Configuration

Set `MaxDepth` through `QueryDepthLimiterOptions` and pass it to the constructor:

```csharp
var limiter = new QueryDepthLimiter(
    logger,
    new QueryDepthLimiterOptions { MaxDepth = 5 });
```

Without options, the limit is `10`.

## Usage

```csharp
var result = limiter.Check(queryString);

if (!result.Allowed)
{
    // Respond with HTTP 400 and the GraphQL error body.
    // result.ToErrorJson() is never null here.
    return BadRequest(result.ToErrorJson());
}

// Continue with execution.
```

Rejections carry the following messages:

| Case                          | `ErrorMessage`                                      |
|-------------------------------|-----------------------------------------------------|
| `null`, empty, or whitespace  | `Query cannot be empty`                             |
| Depth above `MaxDepth`        | `Query depth {Depth} exceeds maximum of {MaxDepth}` |

## Depth measurement

The depth is the maximum number of simultaneously open `{` braces in the document. The scanner runs character by character and:

- Ignores `#` comments up to the end of the line.
- Ignores string literals, including escape sequences (`\"`).
- Ignores block strings (`""" ... """`).
- Counts `{` as +1 and `}` as -1 outside those regions. Depth is the highest value reached.

Consequences:

- Each selection set adds one level. `{ a { b { c } } }` has depth 3.
- Braces inside strings, block strings, and comments do not count.
- The count is based on braces only. Mismatched or unbalanced braces are not reported as errors here. An unclosed `{` still contributes to the depth it reached.
- Since the check is textual, it runs before and independently of GraphQL syntax validation.

## Limitations

- Fragments are not expanded. A depth-shallow query that spreads a deeply nested named fragment is measured as shallow.
- The limiter does not check field count, aliases, or list sizes. Use the complexity analysis for those.
- `MaxDepth` is not validated. A negative value rejects every non-empty query. A value of `0` rejects every query that contains at least one `{`.

## Related

- `docs/ARCHITECTURE.md` describes the position of this check in the request pipeline.
- `docs/query-complexity-guide.md` covers complexity analysis.
