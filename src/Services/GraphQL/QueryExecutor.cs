#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using GraphQLEngine.Domain.Entities;
using GraphQLEngine.Exceptions;
using Microsoft.Extensions.Logging;
using ExecutionContext = GraphQLEngine.Domain.Entities.ExecutionContext;

namespace GraphQLEngine.Services.GraphQL;

/// <summary>
/// Coordinates the full lifecycle of a GraphQL query: parsing, validation,
/// resolution and result formatting. Acts as the top-level entry point that
/// orchestrates the other engine components.
/// </summary>
public sealed class QueryExecutor : IDisposable
{
    private readonly ILogger<QueryExecutor> _logger;
    private readonly GraphQLExecutionService _executionService;
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of <see cref="QueryExecutor"/>.
    /// </summary>
    /// <param name="logger">Logger for diagnostics.</param>
    /// <param name="executionService">The underlying execution service.</param>
    public QueryExecutor(
        ILogger<QueryExecutor> logger,
        GraphQLExecutionService executionService)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _executionService = executionService ?? throw new ArgumentNullException(nameof(executionService));
    }

    /// <summary>
    /// Executes a raw GraphQL query string and returns the result dictionary.
    /// </summary>
    /// <param name="query">The GraphQL query document.</param>
    /// <param name="variables">Optional variables for the query.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A dictionary representing the JSON-serialisable result.</returns>
    public async Task<Dictionary<string, object?>> ExecuteAsync(
        string query,
        Dictionary<string, object?>? variables = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(query))
            throw new GraphQLException("Query document must not be empty.");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            _cts.Token, cancellationToken);

        _logger.LogDebug("Executing query ({Length} chars)", query.Length);

        var result = new Dictionary<string, object?>();
        try
        {
            var parsed = ParseDocument(query);
            var resolved = await ResolveFieldsAsync(parsed, variables, linked.Token);
            result["data"] = resolved;
        }
        catch (GraphQLException ex)
        {
            _logger.LogWarning(ex, "GraphQL error during execution");
            result["data"] = null;
            result["errors"] = new[] { new { message = ex.Message } };
        }

        return result;
    }

    /// <summary>
    /// Executes a query within an existing <see cref="ExecutionContext"/>.
    /// </summary>
    /// <param name="context">The execution context carrying schema and state.</param>
    /// <param name="query">The query document.</param>
    /// <returns>The result dictionary.</returns>
    public async Task<Dictionary<string, object?>> ExecuteWithContextAsync(
        ExecutionContext context,
        string query)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);

        _logger.LogDebug("Executing query in context {ContextId}", context.Id);
        return await ExecuteAsync(query);
    }

    /// <summary>
    /// Validates a query without executing it.
    /// </summary>
    /// <param name="query">The query document to validate.</param>
    /// <returns>A list of validation error messages; empty if valid.</returns>
    public IReadOnlyList<string> Validate(string query)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(query))
        {
            errors.Add("Query must not be empty.");
            return errors;
        }

        int braces = 0;
        foreach (char c in query)
        {
            if (c == '{') braces++;
            else if (c == '}') braces--;
            if (braces < 0)
            {
                errors.Add("Unbalanced closing brace in query.");
                return errors;
            }
        }
        if (braces != 0)
            errors.Add("Unbalanced opening brace in query.");

        return errors;
    }

    /// <summary>
    /// Aborts any in-flight query executions started by this executor.
    /// </summary>
    public void CancelAll()
    {
        _logger.LogInformation("Cancelling all in-flight queries");
        _cts.Cancel();
    }

    private static List<string> ParseDocument(string query)
    {
        var fields = new List<string>();
        var depth = 0;
        var current = new System.Text.StringBuilder();

        foreach (char c in query)
        {
            switch (c)
            {
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    if (depth == 1 && current.Length > 0)
                    {
                        fields.Add(current.ToString().Trim());
                        current.Clear();
                    }
                    break;
                default:
                    if (depth >= 1)
                        current.Append(c);
                    break;
            }
        }

        if (current.Length > 0)
            fields.Add(current.ToString().Trim());

        return fields;
    }

    private Task<Dictionary<string, object?>> ResolveFieldsAsync(
        List<string> fields,
        Dictionary<string, object?>? variables,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var data = new Dictionary<string, object?>();
        foreach (var field in fields)
        {
            if (!string.IsNullOrWhiteSpace(field))
                data[field] = null; // placeholder until resolver is wired
        }

        return Task.FromResult(data);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }
}
