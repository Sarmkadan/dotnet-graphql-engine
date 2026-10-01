#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using GraphQLEngine.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace GraphQLEngine.Services.QueryAnalysis;

/// <summary>
/// Represents a single validation rule that can be applied to a GraphQL
/// query document. Rules return a list of diagnostics (errors/warnings)
/// and can be composed into a validation pipeline.
/// </summary>
public abstract class ValidationRule
{
    /// <summary>
    /// Human-readable name of this rule (e.g. "NoUnusedVariables").
    /// </summary>
    public abstract string RuleName { get; }

    /// <summary>
    /// Severity level: Error rules block execution; Warning rules are advisory.
    /// </summary>
    public virtual ValidationSeverity Severity => ValidationSeverity.Error;

    /// <summary>
    /// Validates the given query document against this rule.
    /// </summary>
    /// <param name="queryDocument">Raw GraphQL query string.</param>
    /// <param name="schema">The schema to validate against (may be null for syntax rules).</param>
    /// <returns>A list of validation diagnostics; empty if the rule passes.</returns>
    public abstract IReadOnlyList<ValidationDiagnostic> Validate(
        string queryDocument, GraphQLSchema? schema);
}

/// <summary>
/// Ensures that a query document is syntactically well-formed:
/// balanced braces, non-empty, and valid top-level structure.
/// </summary>
public sealed class SyntaxValidationRule : ValidationRule
{
    /// <inheritdoc />
    public override string RuleName => "SyntaxValidation";

    /// <inheritdoc />
    public override IReadOnlyList<ValidationDiagnostic> Validate(
        string queryDocument, GraphQLSchema? schema)
    {
        var diagnostics = new List<ValidationDiagnostic>();

        if (string.IsNullOrWhiteSpace(queryDocument))
        {
            diagnostics.Add(new ValidationDiagnostic(
                RuleName, "Query document must not be empty.", Severity));
            return diagnostics;
        }

        int depth = 0;
        int line = 1;
        foreach (char c in queryDocument)
        {
            if (c == '\n') line++;
            if (c == '{') depth++;
            else if (c == '}') depth--;

            if (depth < 0)
            {
                diagnostics.Add(new ValidationDiagnostic(
                    RuleName, $"Unexpected closing brace at line {line}.", Severity));
                return diagnostics;
            }
        }

        if (depth != 0)
        {
            diagnostics.Add(new ValidationDiagnostic(
                RuleName,
                $"Unbalanced braces: {depth} unclosed opening brace(s).",
                Severity));
        }

        return diagnostics;
    }
}

/// <summary>
/// Validates that the query's root operation exists in the schema.
/// </summary>
public sealed class OperationExistsRule : ValidationRule
{
    /// <inheritdoc />
    public override string RuleName => "OperationExists";

    /// <inheritdoc />
    public override IReadOnlyList<ValidationDiagnostic> Validate(
        string queryDocument, GraphQLSchema? schema)
    {
        var diagnostics = new List<ValidationDiagnostic>();

        if (schema is null)
            return diagnostics; // cannot validate without schema

        var trimmed = queryDocument.AsSpan().Trim();

        if (trimmed.StartsWith("mutation", StringComparison.OrdinalIgnoreCase)
            && schema.MutationType is null)
        {
            diagnostics.Add(new ValidationDiagnostic(
                RuleName, "Schema does not define a mutation type.", Severity));
        }
        else if (trimmed.StartsWith("subscription", StringComparison.OrdinalIgnoreCase)
            && schema.SubscriptionType is null)
        {
            diagnostics.Add(new ValidationDiagnostic(
                RuleName, "Schema does not define a subscription type.", Severity));
        }
        else if (schema.QueryType is null)
        {
            diagnostics.Add(new ValidationDiagnostic(
                RuleName, "Schema does not define a query type.", Severity));
        }

        return diagnostics;
    }
}

/// <summary>
/// Limits query depth to prevent abuse.
/// </summary>
public sealed class MaxDepthValidationRule : ValidationRule
{
    private readonly int _maxDepth;

    /// <inheritdoc />
    public override string RuleName => "MaxDepth";

    /// <summary>
    /// Creates a depth validation rule.
    /// </summary>
    /// <param name="maxDepth">Maximum allowed nesting depth.</param>
    public MaxDepthValidationRule(int maxDepth = 10)
    {
        _maxDepth = maxDepth > 0 ? maxDepth
            : throw new ArgumentOutOfRangeException(nameof(maxDepth));
    }

    /// <inheritdoc />
    public override IReadOnlyList<ValidationDiagnostic> Validate(
        string queryDocument, GraphQLSchema? schema)
    {
        var diagnostics = new List<ValidationDiagnostic>();
        int maxSeen = 0;
        int depth = 0;

        foreach (char c in queryDocument)
        {
            if (c == '{') { depth++; if (depth > maxSeen) maxSeen = depth; }
            else if (c == '}') depth--;
        }

        if (maxSeen > _maxDepth)
        {
            diagnostics.Add(new ValidationDiagnostic(
                RuleName,
                $"Query depth {maxSeen} exceeds maximum allowed depth of {_maxDepth}.",
                ValidationSeverity.Error));
        }

        return diagnostics;
    }
}

/// <summary>
/// Orchestrates multiple <see cref="ValidationRule"/> instances against a query.
/// </summary>
public sealed class ValidationPipeline
{
    private readonly ILogger<ValidationPipeline> _logger;
    private readonly List<ValidationRule> _rules = new();

    /// <summary>
    /// Initializes a new validation pipeline.
    /// </summary>
    /// <param name="logger">Logger for validation diagnostics.</param>
    public ValidationPipeline(ILogger<ValidationPipeline> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Adds a rule to the pipeline.
    /// </summary>
    /// <param name="rule">The rule to add.</param>
    /// <returns>This pipeline for chaining.</returns>
    public ValidationPipeline AddRule(ValidationRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        _rules.Add(rule);
        return this;
    }

    /// <summary>
    /// Runs all registered rules and returns the combined diagnostics.
    /// </summary>
    /// <param name="queryDocument">The query to validate.</param>
    /// <param name="schema">The schema context.</param>
    /// <returns>All diagnostics from all rules.</returns>
    public IReadOnlyList<ValidationDiagnostic> RunAll(
        string queryDocument, GraphQLSchema? schema = null)
    {
        var all = new List<ValidationDiagnostic>();
        foreach (var rule in _rules)
        {
            var results = rule.Validate(queryDocument, schema);
            all.AddRange(results);
            _logger.LogDebug("Rule {Rule}: {Count} diagnostic(s)",
                rule.RuleName, results.Count);
        }

        return all;
    }
}

/// <summary>
/// A single diagnostic produced by a <see cref="ValidationRule"/>.
/// </summary>
public sealed class ValidationDiagnostic
{
    /// <summary>Name of the rule that produced this diagnostic.</summary>
    public string RuleName { get; }

    /// <summary>Human-readable message.</summary>
    public string Message { get; }

    /// <summary>Severity level.</summary>
    public ValidationSeverity Severity { get; }

    /// <summary>
    /// Initializes a new diagnostic.
    /// </summary>
    public ValidationDiagnostic(string ruleName, string message, ValidationSeverity severity)
    {
        RuleName = ruleName;
        Message = message;
        Severity = severity;
    }
}

/// <summary>
/// Severity of a validation diagnostic.
/// </summary>
public enum ValidationSeverity
{
    /// <summary>Informational notice.</summary>
    Info,
    /// <summary>Potential issue that does not block execution.</summary>
    Warning,
    /// <summary>Blocking error that prevents execution.</summary>
    Error
}
