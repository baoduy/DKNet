// <copyright file="ConstantParameterizer.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace DKNet.EfCore.Specifications.Dynamics;

/// <summary>
///     Rewrites every non-null <see cref="ConstantExpression" /> in an already-parsed expression into a field read
///     on a <see cref="StrongBox{T}" />. EF Core binds such a member access as a query parameter instead of inlining
///     the value as a SQL literal.
/// </summary>
/// <remarks>
///     Runs after parsing, so Dynamic LINQ has already promoted every literal and <c>@N</c> value to its operand's
///     type (<see langword="double" /> to <see langword="decimal" />, for one). Wrapping while parsing, as
///     <c>ParsingConfig.UseParameterizedNamesInDynamicQuery</c> does, happens before that promotion and breaks it.
///     A <see langword="null" /> constant is left alone so EF Core still renders it as <c>IS NULL</c>.
/// </remarks>
internal sealed class ConstantParameterizer : ExpressionVisitor
{
    #region Fields

    private static readonly ConstantParameterizer Instance = new();

    #endregion

    #region Methods

    /// <summary>Returns <paramref name="expression" /> with every non-null constant bound as a parameter.</summary>
    /// <typeparam name="T">Entity type.</typeparam>
    /// <param name="expression">A parsed predicate.</param>
    /// <returns>The rewritten predicate.</returns>
    public static Expression<Func<T, bool>> Parameterize<T>(Expression<Func<T, bool>> expression) =>
        (Expression<Func<T, bool>>)Instance.Visit(expression);

    /// <inheritdoc />
    protected override Expression VisitConstant(ConstantExpression node)
    {
        if (node.Value is null) return node;

        var box = Activator.CreateInstance(typeof(StrongBox<>).MakeGenericType(node.Type), node.Value)!;
        return Expression.Field(Expression.Constant(box), nameof(StrongBox<object>.Value));
    }

    #endregion
}
