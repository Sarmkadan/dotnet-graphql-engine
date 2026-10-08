# DataLoaderService

A service that collects keys for a named loader, loads them in one batch call, and maps the results back to each key. It is the engine's answer to the N+1 query problem: resolvers request keys one by one, and the batch function is invoked once per request with all collected keys.

Source: `src/Services/DataLoader/DataLoaderService.cs`
Namespace: `GraphQLEngine.Services.DataLoader`
Related types: `GraphQLEngine.Domain.Entities.DataLoaderRequest`, `GraphQLEngine.Domain.Entities.DataLoaderState`

## Batching behavior

Batching is driven by explicit calls, not by a timer or a scheduler.

1. A batch function is registered per loader name with `RegisterBatchFunction`.
2. A request is created with `CreateRequest(loaderName, executionContextId)`. The request starts in `DataLoaderState.Pending`.
3. Keys are added with `LoadKey(requestId, key)`. Duplicate keys are ignored (keys are compared with `Equals`), so `BatchSize` counts distinct keys only. `null` keys are rejected.
4. Batch execution happens when `ExecuteAsync(requestId)` or `FlushAllAsync(executionContextId)` is called. The batch function is called once with a snapshot of all keys, in insertion order.
5. Results are mapped to keys by position: `results[i]` is stored for `Keys[i]`. Extra results are ignored.
6. Every key is guaranteed a result entry. Keys that the batch function did not answer (missing from the returned list, or the whole list is `null`) are stored as `null`. This prevents nested resolvers from triggering a second load for the same key.

Special cases:

- **Empty batch**: if no keys were added, the request is marked executed (`Completed`) and the batch function is not called.
- **No batch function registered**: an error is recorded ("No batch function found for loader: ..."), and the request ends in `Failed`.
- **Batch function throws**: the exception is logged and caught. The error "Execution failed: <message>" is recorded, and the request ends in `Failed`. The exception is not rethrown.

### Request states

| State | Meaning |
|---|---|
| `Pending` | Created, keys may still be added. |
| `Executing` | Batch function is running. |
| `Completed` | Executed with no errors. |
| `Failed` | Executed with at least one error (missing batch function, exception). |
| `Cancelled` | Defined in the enum; this service never sets it. |

## API

### `void RegisterBatchFunction(string loaderName, Func<List<object>, Task<List<object?>>> batchFunction)`

Registers or replaces the batch function for `loaderName`.

- **Throws**: `ArgumentException` if `loaderName` is null or empty; `ArgumentNullException` if `batchFunction` is null.
- **Side effects**: logs at Information level.

### `DataLoaderRequest CreateRequest(string loaderName, string executionContextId)`

Creates a new request in `Pending` state and tracks it as active.

- **Returns**: the new `DataLoaderRequest`. Its `Id` is a new GUID string.
- **Throws**: `ArgumentException` if either argument is null or empty.
- **Note**: the loader name is not checked against registered batch functions here. A missing function is reported at execution time.

### `void LoadKey(string requestId, object key)`

Adds a key to a request's batch.

- **Throws**: `InvalidOperationException` if no request has that ID; `ArgumentNullException` if `key` is null.
- **Note**: there is no state check. Keys can be added after execution, and they are only loaded if the request is executed again.

### `Task<DataLoaderRequest> ExecuteAsync(string requestId)`

Runs the batch function for one request and returns the same request object.

- **Returns**: the request, with `State` set to `Completed` or `Failed`, `ExecutedAt` and `ExecutionTimeMs` filled in, and `Results` populated.
- **Throws**: `InvalidOperationException` if no request has that ID. Errors from the batch function are not thrown; they are recorded on the request.
- **Note**: there is no guard against re-execution. Calling it again on an executed request runs the batch function again with the current keys.

### `Task FlushAllAsync(string executionContextId)`

Executes every request in the given execution context that is still `Pending`. Requests run one after another, not in parallel.

- **Throws**: `ArgumentException` if `executionContextId` is null or empty.
- **Use**: call this once the keys for an execution context have been collected, before resolvers read results.

### `DataLoaderRequest? GetRequest(string requestId)`

Returns the tracked request, or `null` if it does not exist or was removed.

### `object? GetResult(string requestId, object key)`

Returns the stored result for `key` in the request.

- **Returns**: the value, `null` if the stored value is `null`, or `null` if the request or key is unknown. Use `GetRequest(...)` and `TryGetResult` if you need to tell these cases apart.
- **Note**: the value is returned without a type check. The caller must cast it.

### `bool RemoveRequest(string requestId)`

Stops tracking a request.

- **Returns**: `true` if the request was removed, `false` if it was not found.

### `int ClearCompletedRequests()`

Removes all requests in `Completed` or `Failed` state.

- **Returns**: the number of requests removed.
- **Side effects**: logs the count at Information level.

### `Dictionary<string, object> GetStatistics()`

Returns a snapshot with these keys:

| Key | Value |
|---|---|
| `ActiveRequests` | Number of tracked requests (any state). |
| `RegisteredLoaders` | Number of registered batch functions. |
| `TotalKeysLoaded` | Sum of `BatchSize` over tracked requests. |
| `Timestamp` | `DateTime.UtcNow` at the time of the call. |

## Usage example

```csharp
var loaders = serviceProvider.GetRequiredService<DataLoaderService>();

loaders.RegisterBatchFunction("user", async keys =>
{
    var ids = keys.Cast<int>().ToList();
    var users = await userRepository.GetByIdsAsync(ids);
    return ids.Select(id => (object?)users.FirstOrDefault(u => u.Id == id)).ToList();
});

var request = loaders.CreateRequest("user", executionContextId);
loaders.LoadKey(request.Id, 1);
loaders.LoadKey(request.Id, 2);
loaders.LoadKey(request.Id, 1); // duplicate, ignored

await loaders.ExecuteAsync(request.Id); // batch function called once with [1, 2]

var user = loaders.GetResult(request.Id, 1);

loaders.ClearCompletedRequests();
```

## Notes and limitations

- **Thread safety**: requests are stored in a plain `Dictionary<string, DataLoaderRequest>` with no locking. Concurrent calls from multiple threads on the same service instance are not safe.
- **Key equality**: keys are stored in a `List` and results in a `Dictionary`, both using `object.Equals` and `GetHashCode`. Custom key types must implement these correctly.
- **Result ordering**: `DataLoaderRequest.GetOrderedResults()` returns results in key order. This service does not call it; it is available on the entity.
- **No time-based batching**: keys are batched only by the explicit `ExecuteAsync` or `FlushAllAsync` call.
