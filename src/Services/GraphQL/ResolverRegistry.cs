#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace GraphQLEngine.Services.GraphQL;

/// <summary>
/// Thread-safe registry that maps GraphQL field paths (e.g. "Query.users")
/// to their resolver delegates. Supports both synchronous and asynchronous
/// resolvers, and provides lookup, removal and bulk-clear operations.
/// </summary>
public sealed class ResolverRegistry : IDisposable
{
    private readonly ILogger<ResolverRegistry> _logger;
    private readonly ConcurrentDictionary<string, Func<object?, CancellationToken, Task<object?>>> _resolvers = new();
    private bool _disposed;

    /// <summary>
    /// Initializes a new <see cref="ResolverRegistry"/>.
    /// </summary>
    /// <param name="logger">Logger for diagnostics.</param>
    public ResolverRegistry(ILogger<ResolverRegistry> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Gets the number of registered resolvers.
    /// </summary>
    public int Count => _resolvers.Count;

    /// <summary>
    /// Registers an asynchronous resolver for the given field path.
    /// Overwrites any previously registered resolver for the same path.
    /// </summary>
    /// <param name="fieldPath">Dot-separated field path (e.g. "Query.user").</param>
    /// <param name="resolver">The async resolver delegate.</param>
    public void Register(string fieldPath, Func<object?, CancellationToken, Task<object?>> resolver)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateFieldPath(fieldPath);
        ArgumentNullException.ThrowIfNull(resolver);

        _resolvers[fieldPath] = resolver;
        _logger.LogDebug("Registered resolver for {FieldPath}", fieldPath);
    }

    /// <summary>
    /// Registers a synchronous resolver, wrapping it as an async delegate.
    /// </summary>
    /// <param name="fieldPath">Dot-separated field path.</param>
    /// <param name="resolver">The synchronous resolver delegate.</param>
    public void RegisterSync(string fieldPath, Func<object?, object?> resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        Register(fieldPath, (ctx, _) => Task.FromResult(resolver(ctx)));
    }

    /// <summary>
    /// Attempts to retrieve the resolver for the specified field path.
    /// </summary>
    /// <param name="fieldPath">The field path to look up.</param>
    /// <param name="resolver">The resolver if found; otherwise <c>null</c>.</param>
    /// <returns><c>true</c> if a resolver was found.</returns>
    public bool TryGetResolver(string fieldPath, out Func<object?, CancellationToken, Task<object?>>? resolver)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _resolvers.TryGetValue(fieldPath, out resolver);
    }

    /// <summary>
    /// Removes the resolver registered under the given field path.
    /// </summary>
    /// <param name="fieldPath">The field path to unregister.</param>
    /// <returns><c>true</c> if the resolver was found and removed.</returns>
    public bool Unregister(string fieldPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var removed = _resolvers.TryRemove(fieldPath, out _);
        if (removed)
            _logger.LogDebug("Unregistered resolver for {FieldPath}", fieldPath);
        return removed;
    }

    /// <summary>
    /// Removes all registered resolvers.
    /// </summary>
    public void Clear()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var count = _resolvers.Count;
        _resolvers.Clear();
        _logger.LogInformation("Cleared {Count} resolvers from registry", count);
    }

    private static void ValidateFieldPath(string fieldPath)
    {
        if (string.IsNullOrWhiteSpace(fieldPath))
            throw new ArgumentException("Field path must not be empty.", nameof(fieldPath));

        if (!fieldPath.Contains('.'))
            throw new ArgumentException(
                "Field path must be dot-separated (e.g. 'Query.user').", nameof(fieldPath));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _resolvers.Clear();
    }
}
