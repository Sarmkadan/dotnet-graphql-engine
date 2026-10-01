#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace GraphQLEngine.Middleware;

/// <summary>
/// Delegate representing the next step in the field resolution pipeline.
/// </summary>
/// <param name="context">The field resolution context.</param>
/// <param name="cancellationToken">Cancellation token.</param>
/// <returns>The resolved value.</returns>
public delegate Task<object?> FieldResolverDelegate(
    FieldResolutionContext context, CancellationToken cancellationToken);

/// <summary>
/// Builds and executes a middleware pipeline around individual field resolvers.
/// Each middleware can inspect/modify the context before and after the next
/// delegate runs, enabling cross-cutting concerns like logging, caching,
/// authorization and metrics.
/// </summary>
public sealed class FieldMiddleware : IDisposable
{
    private readonly ILogger<FieldMiddleware> _logger;
    private readonly List<Func<FieldResolverDelegate, FieldResolverDelegate>> _components = new();
    private FieldResolverDelegate? _pipeline;
    private bool _disposed;

    /// <summary>
    /// Initializes a new <see cref="FieldMiddleware"/> pipeline.
    /// </summary>
    /// <param name="logger">Logger for pipeline diagnostics.</param>
    public FieldMiddleware(ILogger<FieldMiddleware> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Adds a middleware component to the pipeline. Components execute in
    /// the order they are added (outermost first).
    /// </summary>
    /// <param name="middleware">
    /// A function that receives the next delegate and returns a wrapping delegate.
    /// </param>
    /// <returns>This instance for chaining.</returns>
    public FieldMiddleware Use(Func<FieldResolverDelegate, FieldResolverDelegate> middleware)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(middleware);

        _components.Add(middleware);
        _pipeline = null; // invalidate cached pipeline
        _logger.LogDebug("Added middleware component (total: {Count})", _components.Count);
        return this;
    }

    /// <summary>
    /// Adds a logging middleware that records field resolution timing.
    /// </summary>
    /// <returns>This instance for chaining.</returns>
    public FieldMiddleware UseLogging()
    {
        return Use(next => async (ctx, ct) =>
        {
            var sw = Stopwatch.StartNew();
            _logger.LogDebug("Resolving field {FieldName}", ctx.FieldName);
            try
            {
                var result = await next(ctx, ct);
                sw.Stop();
                _logger.LogDebug("Resolved {FieldName} in {ElapsedMs}ms",
                    ctx.FieldName, sw.ElapsedMilliseconds);
                return result;
            }
            catch (Exception ex)
            {
                sw.Stop();
                _logger.LogError(ex, "Error resolving {FieldName} after {ElapsedMs}ms",
                    ctx.FieldName, sw.ElapsedMilliseconds);
                throw;
            }
        });
    }

    /// <summary>
    /// Adds a timeout middleware that cancels resolution after the given duration.
    /// </summary>
    /// <param name="timeout">Maximum time allowed for field resolution.</param>
    /// <returns>This instance for chaining.</returns>
    public FieldMiddleware UseTimeout(TimeSpan timeout)
    {
        return Use(next => async (ctx, ct) =>
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            return await next(ctx, cts.Token);
        });
    }

    /// <summary>
    /// Executes the built pipeline with the given terminal resolver.
    /// </summary>
    /// <param name="context">The field resolution context.</param>
    /// <param name="terminalResolver">The actual resolver to call at the end.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved value.</returns>
    public async Task<object?> InvokeAsync(
        FieldResolutionContext context,
        FieldResolverDelegate terminalResolver,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(terminalResolver);

        var pipeline = BuildPipeline(terminalResolver);
        return await pipeline(context, cancellationToken);
    }

    private FieldResolverDelegate BuildPipeline(FieldResolverDelegate terminal)
    {
        if (_pipeline is not null)
            return _pipeline;

        var current = terminal;
        for (int i = _components.Count - 1; i >= 0; i--)
        {
            current = _components[i](current);
        }

        _pipeline = current;
        return _pipeline;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _components.Clear();
        _pipeline = null;
    }
}

/// <summary>
/// Context passed through the field middleware pipeline, carrying the
/// field name, parent value, arguments and extensible properties.
/// </summary>
public sealed class FieldResolutionContext
{
    /// <summary>
    /// The name of the field being resolved.
    /// </summary>
    public string FieldName { get; }

    /// <summary>
    /// The parent/source object of the current field.
    /// </summary>
    public object? Source { get; set; }

    /// <summary>
    /// Arguments passed to the field.
    /// </summary>
    public IReadOnlyDictionary<string, object?> Arguments { get; }

    /// <summary>
    /// Extensible property bag for middleware to share state.
    /// </summary>
    public Dictionary<string, object?> Properties { get; } = new();

    /// <summary>
    /// Initializes a new <see cref="FieldResolutionContext"/>.
    /// </summary>
    /// <param name="fieldName">The field name.</param>
    /// <param name="source">The parent object.</param>
    /// <param name="arguments">The field arguments.</param>
    public FieldResolutionContext(
        string fieldName,
        object? source = null,
        IReadOnlyDictionary<string, object?>? arguments = null)
    {
        FieldName = fieldName ?? throw new ArgumentNullException(nameof(fieldName));
        Source = source;
        Arguments = arguments ?? new Dictionary<string, object?>();
    }
}
