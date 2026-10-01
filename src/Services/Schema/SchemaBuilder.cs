#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using GraphQLEngine.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace GraphQLEngine.Services.Schema;

/// <summary>
/// Fluent builder for constructing <see cref="GraphQLSchema"/> instances
/// programmatically. Supports adding types, fields and directives with
/// validation at build time.
/// </summary>
public sealed class SchemaBuilder
{
    private readonly ILogger<SchemaBuilder> _logger;
    private readonly GraphQLSchema _schema = new();
    private readonly List<string> _errors = new();

    /// <summary>
    /// Initializes a new <see cref="SchemaBuilder"/>.
    /// </summary>
    /// <param name="logger">Logger for build diagnostics.</param>
    public SchemaBuilder(ILogger<SchemaBuilder> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Sets the schema name.
    /// </summary>
    /// <param name="name">A non-empty schema name.</param>
    /// <returns>This builder for chaining.</returns>
    public SchemaBuilder WithName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Schema name must not be empty.", nameof(name));

        _schema.Name = name;
        return this;
    }

    /// <summary>
    /// Sets the schema description.
    /// </summary>
    /// <param name="description">Optional description text.</param>
    /// <returns>This builder for chaining.</returns>
    public SchemaBuilder WithDescription(string? description)
    {
        _schema.Description = description;
        return this;
    }

    /// <summary>
    /// Adds a <see cref="GraphQLType"/> as the root query type.
    /// </summary>
    /// <param name="queryType">The root query type.</param>
    /// <returns>This builder for chaining.</returns>
    public SchemaBuilder WithQueryType(GraphQLType queryType)
    {
        ArgumentNullException.ThrowIfNull(queryType);
        _schema.QueryType = queryType;
        _logger.LogDebug("Set query type: {TypeName}", queryType.Name);
        return this;
    }

    /// <summary>
    /// Adds a <see cref="GraphQLType"/> as the root mutation type.
    /// </summary>
    /// <param name="mutationType">The root mutation type.</param>
    /// <returns>This builder for chaining.</returns>
    public SchemaBuilder WithMutationType(GraphQLType mutationType)
    {
        ArgumentNullException.ThrowIfNull(mutationType);
        _schema.MutationType = mutationType;
        _logger.LogDebug("Set mutation type: {TypeName}", mutationType.Name);
        return this;
    }

    /// <summary>
    /// Adds a <see cref="GraphQLType"/> as the root subscription type.
    /// </summary>
    /// <param name="subscriptionType">The root subscription type.</param>
    /// <returns>This builder for chaining.</returns>
    public SchemaBuilder WithSubscriptionType(GraphQLType subscriptionType)
    {
        ArgumentNullException.ThrowIfNull(subscriptionType);
        _schema.SubscriptionType = subscriptionType;
        _logger.LogDebug("Set subscription type: {TypeName}", subscriptionType.Name);
        return this;
    }

    /// <summary>
    /// Registers a named type in the schema's type map.
    /// </summary>
    /// <param name="type">The type to register.</param>
    /// <returns>This builder for chaining.</returns>
    public SchemaBuilder AddType(GraphQLType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        _schema.AddType(type);
        _logger.LogDebug("Registered type: {TypeName}", type.Name);
        return this;
    }

    /// <summary>
    /// Validates the accumulated schema and returns the built instance.
    /// Throws <see cref="InvalidOperationException"/> when validation fails.
    /// </summary>
    /// <returns>The fully constructed <see cref="GraphQLSchema"/>.</returns>
    public GraphQLSchema Build()
    {
        _errors.Clear();

        if (string.IsNullOrWhiteSpace(_schema.Name))
            _errors.Add("Schema must have a name.");

        if (_schema.QueryType is null)
            _errors.Add("Schema must define a root query type.");

        if (_errors.Count > 0)
        {
            var message = string.Join("; ", _errors);
            _logger.LogError("Schema validation failed: {Errors}", message);
            throw new InvalidOperationException($"Schema validation failed: {message}");
        }

        _schema.UpdatedAt = DateTime.UtcNow;
        _logger.LogInformation("Schema '{Name}' built successfully with {TypeCount} types",
            _schema.Name, _schema.Types.Count);

        return _schema;
    }
}
