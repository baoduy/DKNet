// <copyright file="DynamicPredicateExtensions.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Linq.Dynamic.Core;
using System.Linq.Dynamic.Core.Exceptions;
using System.Linq.Expressions;
using DKNet.EfCore.Specifications.Dynamics;
using DKNet.EfCore.Specifications.Extensions;

// ReSharper disable once CheckNamespace
namespace LinqKit;

/// <summary>
///     Provides dynamic predicate helpers for LinqKit predicates.
/// </summary>
public static class DynamicPredicateExtensions
{
    #region Constants

    /// <summary>
    ///     Parsing configuration for the typed <c>(property, Ops, value)</c> path.
    ///     <see cref="ParsingConfig.UseParameterizedNamesInDynamicQuery" /> is required: the default
    ///     configuration renders each filter value as a <see cref="ConstantExpression" />, which EF Core
    ///     inlines into the SQL as a literal. Every distinct filter value then yields distinct command
    ///     text and a distinct server-side query plan — plan-cache pollution on the list-endpoint path.
    /// </summary>
    private static readonly ParsingConfig ParameterizedConfig = new() { UseParameterizedNamesInDynamicQuery = true };

    #endregion

    #region Methods

    /// <summary>
    ///     Builds a dynamic predicate for a property filter.
    /// </summary>
    /// <typeparam name="T">Entity type.</typeparam>
    /// <param name="propertyName">Property name or dotted path.</param>
    /// <param name="operation">Filter operation.</param>
    /// <param name="value">Filter value.</param>
    /// <returns>A parsed predicate, or <see langword="null"/> when invalid.</returns>
    private static Expression<Func<T, bool>>? BuildDynamicExpression<T>(string propertyName,
        Ops operation, object? value)
    {
        // An integer cast to Ops has no clause to build; it is one more unusable condition, not an exception.
        if (!Enum.IsDefined(operation))
            return null;

        // Validate property name contains only safe characters and normalize it (PascalCase each segment)
        // in one pass - avoids re-running ToPascalCase a second time just to get the value back.
        if (!DynamicPredicateBuilderExtensions.TryNormalizePropertyName(propertyName, out var normalizedPath))
            return null;

        var propType = typeof(T).ResolvePropertyType(normalizedPath);
        if (propType == null)
            return null;

        // IsNull/IsNotNull take no value, so none of the value validations below can apply — an enum column
        // would otherwise be rejected because no ignored value converts to the enum. Build and parse the
        // value-less clause directly. A non-nullable value type cannot be compared to null; the parser
        // rejects it and that field simply does not support the operation.
        if (operation is Ops.IsNull or Ops.IsNotNull)
            return ParseOrNull<T>(DynamicPredicateBuilderExtensions.BuildClause(normalizedPath, operation, null, 0), null);

        if (!TryCoerceFilterValue(propType, operation, value, out var coercedValue))
            return null;

        // Adjust operation for type
        var op = propType.AdjustOperationForValueType(operation);

        // Build the dynamic LINQ predicate string using shared BuildClause method
        var predicateString = DynamicPredicateBuilderExtensions.BuildClause(normalizedPath, op, coercedValue, 0);

        return ParseOrNull<T>(predicateString, coercedValue);
    }

    /// <summary>
    ///     Validates <paramref name="value" /> for <paramref name="operation" /> and coerces it to the property's
    ///     CLR type (an element-typed array for In/NotIn).
    /// </summary>
    /// <returns><see langword="false" /> when the value is unusable for the property.</returns>
    private static bool TryCoerceFilterValue(Type propType, Ops operation, object? value, out object? coercedValue)
    {
        coercedValue = value;

        // Validate array value for In/NotIn operations
        if (!DynamicPredicateBuilderExtensions.ValidateArrayValue(value, operation))
            return false;

        // Coerce a string collection for In/NotIn element-wise up front, so the string[] a query string yields
        // becomes the typed array both the enum validation below and the Dynamic LINQ Contains() clause need.
        // A collection of any other element type is left untouched for the checks below to accept (an already
        // typed OrderStatus[]) or skip (an int[] for an enum property - element-wise coercion of non-string
        // elements remains out of scope, DRK-39).
        var isArrayOperation = operation is Ops.In or Ops.NotIn;
        if (isArrayOperation && value is IEnumerable<string> textValues
            && !propType.TryCoerceArray(textValues, out coercedValue))
            return false;

        // Validate enum value if needed
        if (!propType.ValidateEnumValue(coercedValue))
            return false;

        // Coerce scalar values (e.g. strings) to the property's CLR type; In/NotIn arrays are already typed
        return isArrayOperation || propType.TryCoerceValue(value, out coercedValue);
    }

    /// <summary>
    ///     Parses a Dynamic LINQ predicate string, passing <paramref name="value" /> as <c>@0</c> when it is set.
    /// </summary>
    /// <returns>The parsed predicate, or <see langword="null" /> when the parser rejects the clause.</returns>
    private static Expression<Func<T, bool>>? ParseOrNull<T>(string predicateString, object? value)
    {
        try
        {
            // Use System.Linq.Dynamic.Core to parse the predicate string
            // For In/NotIn, value is the array passed as @0 parameter
            return value == null
                ? DynamicExpressionParser.ParseLambda<T, bool>(ParameterizedConfig, false, predicateString)
                : DynamicExpressionParser.ParseLambda<T, bool>(ParameterizedConfig, false, predicateString, value);
        }
        catch (ParseException)
        {
            // The clause resolved a property but the parser rejected the comparison — a navigation property
            // matched against a scalar value ("Category == \"x\"") or a non-nullable value type compared to
            // null being the reachable cases. This is one more kind of unusable condition, and it gets the
            // same answer as every other one: null, so DynamicAnd skips it and TryBuildPredicate reports it,
            // instead of the exception surfacing as a 500 out of an endpoint that was handed nothing but a
            // query string.
            return null;
        }
    }

    /// <summary>
    ///     Builds a standalone predicate for a single property filter, reporting failure explicitly instead of
    ///     silently skipping it the way <c>DynamicAnd</c>/<c>DynamicOr</c> do.
    /// </summary>
    /// <remarks>
    ///     Silently dropping an unusable condition is the right behaviour when composing internally — a caller
    ///     that passes an absent optional filter wants the predicate unchanged. It is the wrong behaviour at a
    ///     trust boundary such as an HTTP endpoint, where a dropped filter hands the caller unfiltered data
    ///     under a query that looked like it applied. Validate with this first, then compose.
    /// </remarks>
    /// <typeparam name="T">Entity type.</typeparam>
    /// <param name="propertyName">Property name or dotted path.</param>
    /// <param name="operation">Filter operation.</param>
    /// <param name="value">Filter value; a collection for <see cref="Ops.In" />/<see cref="Ops.NotIn" />.</param>
    /// <param name="predicate">The parsed predicate on success; otherwise <see langword="null" />.</param>
    /// <returns>
    ///     <see langword="true" /> when the property resolved on <typeparamref name="T" /> and
    ///     <paramref name="value" /> was usable with <paramref name="operation" />; otherwise
    ///     <see langword="false" />.
    /// </returns>
    public static bool TryBuildPredicate<T>(string propertyName, Ops operation, object? value,
        out Expression<Func<T, bool>>? predicate)
    {
        predicate = BuildDynamicExpression<T>(propertyName, operation, value);
        return predicate is not null;
    }

    /// <summary>
    ///     Validates and parses a raw dynamic LINQ expression string into a typed lambda whose values are bound
    ///     as SQL parameters.
    /// </summary>
    /// <remarks>
    ///     Parses with <see cref="ParsingConfig.Default" />, not <see cref="ParameterizedConfig" />: that config
    ///     wraps values before Dynamic LINQ promotes them, so <c>"Price &gt; 100.5"</c> against a
    ///     <see langword="decimal" /> member would fail to parse. <see cref="ConstantParameterizer" /> binds the
    ///     values after parsing instead.
    /// </remarks>
    /// <typeparam name="T">Entity type.</typeparam>
    /// <param name="expression">Dynamic LINQ expression.</param>
    /// <param name="values">Expression parameter values.</param>
    /// <returns>The parsed predicate expression.</returns>
    private static Expression<Func<T, bool>> ParseDynamicExpression<T>(string expression, object?[] values)
    {
        DynamicPredicateBuilderExtensions.ValidateExpression(expression);
        return ConstantParameterizer.Parameterize(
            DynamicExpressionParser.ParseLambda<T, bool>(ParsingConfig.Default, false, expression, values));
    }

    #endregion

    extension<T>(ExpressionStarter<T> predicate)
    {
        /// <summary>
        ///     Adds a dynamic condition using AND.
        /// </summary>
        /// <remarks>
        ///     If <paramref name="value" /> cannot be converted to the target property's type, the condition
        ///     is silently skipped and the predicate is returned unchanged, rather than throwing.
        /// </remarks>
        /// <param name="propertyName">Property name or dotted path.</param>
        /// <param name="operation">Filter operation.</param>
        /// <param name="value">Filter value.</param>
        /// <returns>The combined predicate.</returns>
        public Expression<Func<T, bool>> DynamicAnd(string propertyName, Ops operation, object? value)
        {
            var dynamicExpression = BuildDynamicExpression<T>(propertyName, operation, value);
            return dynamicExpression == null ? predicate : predicate.And(dynamicExpression);
        }

        /// <summary>
        ///     Adds a dynamic condition using OR.
        /// </summary>
        /// <remarks>
        ///     If <paramref name="value" /> cannot be converted to the target property's type, the condition
        ///     is silently skipped and the predicate is returned unchanged, rather than throwing.
        /// </remarks>
        /// <param name="propertyName">Property name or dotted path.</param>
        /// <param name="operation">Filter operation.</param>
        /// <param name="value">Filter value.</param>
        /// <returns>The combined predicate.</returns>
        public Expression<Func<T, bool>> DynamicOr(string propertyName, Ops operation, object? value)
        {
            var dynamicExpression = BuildDynamicExpression<T>(propertyName, operation, value);
            return dynamicExpression == null ? predicate : predicate.Or(dynamicExpression);
        }

        /// <summary>
        ///     Parses a dynamic LINQ expression and combines it using AND.
        /// </summary>
        /// <param name="expression">Dynamic LINQ expression.</param>
        /// <param name="values">Expression parameter values.</param>
        /// <returns>The combined predicate.</returns>
        public ExpressionStarter<T> DynamicAnd(string expression,
            params object?[] values) =>
            predicate.And(ParseDynamicExpression<T>(expression, values));

        /// <summary>
        ///     Parses a dynamic LINQ expression and combines it using OR.
        /// </summary>
        /// <param name="expression">Dynamic LINQ expression.</param>
        /// <param name="values">Expression parameter values.</param>
        /// <returns>The combined predicate.</returns>
        public ExpressionStarter<T> DynamicOr(string expression,
            params object?[] values) =>
            predicate.Or(ParseDynamicExpression<T>(expression, values));
    }

    extension<T>(Expression<Func<T, bool>> predicate)
    {
        /// <summary>
        ///     Adds a dynamic condition using AND.
        /// </summary>
        /// <remarks>
        ///     If <paramref name="value" /> cannot be converted to the target property's type, the condition
        ///     is silently skipped and the predicate is returned unchanged, rather than throwing.
        /// </remarks>
        /// <param name="propertyName">Property name or dotted path.</param>
        /// <param name="operation">Filter operation.</param>
        /// <param name="value">Filter value.</param>
        /// <returns>The combined predicate.</returns>
        public Expression<Func<T, bool>> DynamicAnd(string propertyName, Ops operation, object? value)
        {
            var dynamicExpression = BuildDynamicExpression<T>(propertyName, operation, value);
            return dynamicExpression == null ? predicate : predicate.And(dynamicExpression);
        }

        /// <summary>
        ///     Adds a dynamic condition using OR.
        /// </summary>
        /// <remarks>
        ///     If <paramref name="value" /> cannot be converted to the target property's type, the condition
        ///     is silently skipped and the predicate is returned unchanged, rather than throwing.
        /// </remarks>
        /// <param name="propertyName">Property name or dotted path.</param>
        /// <param name="operation">Filter operation.</param>
        /// <param name="value">Filter value.</param>
        /// <returns>The combined predicate.</returns>
        public Expression<Func<T, bool>> DynamicOr(string propertyName, Ops operation, object? value)
        {
            var dynamicExpression = BuildDynamicExpression<T>(propertyName, operation, value);
            return dynamicExpression == null ? predicate : predicate.Or(dynamicExpression);
        }

        /// <summary>
        ///     Parses a dynamic LINQ expression and combines it using AND.
        /// </summary>
        /// <param name="expression">Dynamic LINQ expression.</param>
        /// <param name="values">Expression parameter values.</param>
        /// <returns>The combined predicate.</returns>
        public ExpressionStarter<T> DynamicAnd(string expression,
            params object?[] values) =>
            predicate.And(ParseDynamicExpression<T>(expression, values));

        /// <summary>
        ///     Parses a dynamic LINQ expression and combines it using OR.
        /// </summary>
        /// <param name="expression">Dynamic LINQ expression.</param>
        /// <param name="values">Expression parameter values.</param>
        /// <returns>The combined predicate.</returns>
        public ExpressionStarter<T> DynamicOr(string expression,
            params object?[] values) =>
            predicate.Or(ParseDynamicExpression<T>(expression, values));
    }
}