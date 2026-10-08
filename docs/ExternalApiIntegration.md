# ExternalApiIntegration

`ExternalApiIntegration` (namespace `GraphQLEngine.Integration`) is a small facade for calling external HTTP APIs from the engine. You register named endpoints once, then call them by name with `GetAsync` or `PostAsync`. Each call returns an `ApiResponse<T>` wrapper instead of throwing, and the class keeps per-endpoint call, failure and health counters that can be read through `GetStatistics`.

It is built on the engine's own `HttpClientFactory` (`src/Integration/HttpClientFactory.cs`), which supplies the `HttpClient` instances. The class does not depend on ASP.NET Core.

## Constructor

```csharp
public ExternalApiIntegration(
    HttpClientFactory httpClientFactory,
    ILogger<ExternalApiIntegration> logger)
```

- `httpClientFactory` - the engine's `HttpClientFactory`. Passed as the client name the endpoint name, so each endpoint maps to a named client.
- `logger` - `ILogger<ExternalApiIntegration>`, used for debug, warning and error logs.
- Both arguments throw `ArgumentNullException` when `null`.

## Public API

### RegisterEndpoint

```csharp
public void RegisterEndpoint(string name, string baseUrl, ExternalApiEndpointConfig config)
```

Registers (or replaces, if the name already exists) an endpoint.

- `name` - unique key used in all later calls. Throws `ArgumentException` when empty or whitespace.
- `baseUrl` - base address of the API. Throws `ArgumentException` when empty or whitespace.
- `config` - `ExternalApiEndpointConfig`. Throws `ArgumentNullException` when `null`.

### GetAsync

```csharp
public Task<ApiResponse<T>> GetAsync<T>(
    string endpointName,
    string path,
    Dictionary<string, string>? queryParams = null) where T : class
```

Sends a GET request to `baseUrl + path` and deserializes the response body into `T` with `System.Text.Json`.

- `queryParams` are appended as a query string. Values are escaped with `Uri.EscapeDataString`; keys are not escaped.
- Returns `Failure("Endpoint '<name>' not found")` for an unknown endpoint.
- On a non-success HTTP status, returns `Failure("HTTP <status code>")`.
- Exceptions (network, deserialization) are caught, logged, and returned as `Failure(ex.Message)`.

### PostAsync

```csharp
public Task<ApiResponse<TResponse>> PostAsync<TRequest, TResponse>(
    string endpointName,
    string path,
    TRequest data) where TRequest : class where TResponse : class
```

Sends `data` as JSON in a POST request to `baseUrl + path` and deserializes the response into `TResponse`. Error handling matches `GetAsync`.

### HealthCheckAsync

```csharp
public Task<bool> HealthCheckAsync(string endpointName)
```

Sends a GET request to `{baseUrl}/health`. Returns `true` only for a success status code. On success it sets `IsHealthy = true` and updates `LastHealthCheckAt`. On failure, or on an unknown endpoint, it returns `false`. A health check does not change `CallCount` or `FailureCount`.

### GetStatistics

```csharp
public ExternalApiStatistics GetStatistics()
```

Returns a snapshot of all registered endpoints:

- `TotalEndpoints`, `HealthyEndpoints`
- `TotalCalls`, `TotalFailures`
- `SuccessRate` - `(TotalCalls - TotalFailures) / TotalCalls`, or `0` when there are no calls
- `Endpoints` - a list of `EndpointStats` (name, health, counters, last successful call, last health check)

### Dispose

Clears the internal endpoint dictionary. It does not dispose the `HttpClientFactory`, which is owned by the caller.

## Types

| Type | Purpose |
|------|---------|
| `ExternalApiEndpointConfig` | Endpoint settings: `TimeoutSeconds` (30), `MaxRetries` (3), `RequiresAuthentication`, `AuthenticationToken`, `DefaultHeaders` |
| `ExternalApiEndpoint` | Internal per-endpoint state: name, base URL, config, timestamps, counters, `IsHealthy` |
| `ApiResponse<T>` | Result wrapper: `Success`, `Data`, `Error`, `Timestamp`. Created with `Ok(data)` or `Failure(error)` |
| `ExternalApiStatistics` | Aggregate statistics returned by `GetStatistics` |
| `EndpointStats` | Per-endpoint statistics entry |

## Usage

```csharp
using GraphQLEngine.Integration;

var api = new ExternalApiIntegration(httpClientFactory, logger);

api.RegisterEndpoint(
    name: "menu",
    baseUrl: "https://api.example.com/v1",
    config: new ExternalApiEndpointConfig { TimeoutSeconds = 10 });

var result = await api.GetAsync<MenuDto>(
    "menu",
    "items",
    new Dictionary<string, string> { ["lang"] = "en" });

if (result.Success)
{
    Console.WriteLine(result.Data);
}
else
{
    logger.LogWarning("Menu request failed: {Error}", result.Error);
}

var stats = api.GetStatistics();
```

Always check `Success` before reading `Data`. `Data` is `null` on failure.

## Known limitations

These are behaviors of the current code, documented here so callers do not rely on them by mistake:

- **Config fields are not applied.** `RegisterEndpoint` stores `ExternalApiEndpointConfig`, but `TimeoutSeconds`, `MaxRetries`, `RequiresAuthentication`, `AuthenticationToken` and `DefaultHeaders` are not read by `GetAsync`, `PostAsync` or `HealthCheckAsync`. Timeouts and headers must currently be configured on the named client in `HttpClientFactory`.
- **No retries.** `MaxRetries` has no effect.
- **Health check ignores `path`.** It always calls `{baseUrl}/health`, with no query string.
- **Success with an empty body.** When the JSON body is `null`, `Data` is `null` but `Success` is still `true`.
- **Not thread-safe for registration.** The endpoint dictionary is a plain `Dictionary`. Register all endpoints at startup before concurrent use.
- **Failure messages can leak detail.** `Failure(ex.Message)` returns raw exception text to the caller.
