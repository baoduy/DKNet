// <copyright file="DynamicPredicateParameterizationTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using DKNet.EfCore.Specifications.Dynamics;

namespace EfCore.Specifications.Tests.Dynamics;

/// <summary>
///     Verifies that the typed and the raw-expression <c>DynamicAnd</c>/<c>DynamicOr</c> paths bind filter values as SQL
///     parameters rather than inlining them as literals, so a list endpoint reuses one query plan
///     across every distinct filter value instead of producing one plan per value.
/// </summary>
public class DynamicPredicateParameterizationTests(TestDbFixture fixture) : IClassFixture<TestDbFixture>
{
    #region Fields

    private readonly TestDbContext _context = fixture.Db!;

    #endregion

    #region Methods

    /// <summary>
    ///     Strips <c>ToQueryString()</c>'s <c>.param set @X value</c> debug preamble, leaving only the
    ///     actual SQL command text that gets sent to the database (and cached as a query plan).
    /// </summary>
    private static string CommandTextOnly(string queryString)
    {
        var index = queryString.IndexOf("SELECT", StringComparison.Ordinal);
        return index < 0 ? queryString : queryString[index..];
    }

    private string CommandTextFor(string propertyName, Ops operation, object? value) =>
        CommandTextOnly(_context.Products
            .AsExpandable()
            .Where(PredicateBuilder.New<Product>(true).DynamicAnd(propertyName, operation, value))
            .ToQueryString());

    /// <summary>
    ///     A numeric comparison binds its value as a parameter: the command text carries a placeholder,
    ///     not the value's digits.
    /// </summary>
    [Fact]
    public void DynamicAnd_NumericComparison_BindsValueAsParameter_NotLiteral()
    {
        // Act
        var commandText = CommandTextFor("Price", Ops.GreaterThan, 424242m);

        // Assert
        commandText.ShouldContain("@");
        commandText.ShouldNotContain("424242");
    }

    /// <summary>
    ///     Two predicates differing only in the filter value produce byte-identical command text — the
    ///     property that makes the plan cache work.
    /// </summary>
    [Fact]
    public void DynamicAnd_DifferentValues_ProduceIdenticalCommandText()
    {
        // Act
        var sql1 = CommandTextFor("Price", Ops.GreaterThan, 100m);
        var sql2 = CommandTextFor("Price", Ops.GreaterThan, 250m);

        // Assert
        sql1.ShouldBe(sql2);
    }

    /// <summary>
    ///     The string operations build a two-part clause (<c>prop != null &amp;&amp; prop.Contains(@0)</c>),
    ///     so they are worth asserting separately from the scalar comparisons.
    /// </summary>
    [Fact]
    public void DynamicAnd_Contains_DifferentValues_ProduceIdenticalCommandText()
    {
        // Act
        var sql1 = CommandTextFor("Name", Ops.Contains, "widget");
        var sql2 = CommandTextFor("Name", Ops.Contains, "gadget");

        // Assert
        sql1.ShouldBe(sql2);
        sql1.ShouldNotContain("widget");
    }

    /// <summary>
    ///     A multi-condition predicate — the realistic list-endpoint shape — parameterizes every condition,
    ///     not just the first.
    /// </summary>
    [Fact]
    public void DynamicAnd_MultipleConditions_DifferentValues_ProduceIdenticalCommandText()
    {
        // Act
        var sql1 = CommandTextOnly(_context.Products
            .AsExpandable()
            .Where(PredicateBuilder.New<Product>(true)
                .DynamicAnd("Price", Ops.GreaterThan, 10m)
                .DynamicAnd("StockQuantity", Ops.LessThanOrEqual, 5)
                .DynamicAnd("Name", Ops.StartsWith, "aaa"))
            .ToQueryString());
        var sql2 = CommandTextOnly(_context.Products
            .AsExpandable()
            .Where(PredicateBuilder.New<Product>(true)
                .DynamicAnd("Price", Ops.GreaterThan, 20m)
                .DynamicAnd("StockQuantity", Ops.LessThanOrEqual, 6)
                .DynamicAnd("Name", Ops.StartsWith, "bbb"))
            .ToQueryString());

        // Assert
        sql1.ShouldBe(sql2);
    }

    /// <summary>
    ///     Parameterization must not change which rows come back. The same filter is asserted against
    ///     materialized results, not just SQL text.
    /// </summary>
    [Fact]
    public async Task DynamicAnd_Parameterized_ReturnsSameRowsAsTypedPredicate()
    {
        // Arrange
        var dynamicPredicate = PredicateBuilder.New<Product>(true).DynamicAnd("Price", Ops.GreaterThan, 100m);

        // Act
        var viaDynamic = await _context.Products.AsExpandable().Where(dynamicPredicate)
            .Select(p => p.Id).ToListAsync();
        var viaTyped = await _context.Products.Where(p => p.Price > 100m)
            .Select(p => p.Id).ToListAsync();

        // Assert
        viaDynamic.ShouldBe(viaTyped, ignoreOrder: true);
    }

    #endregion

    #region Raw-expression overloads (DRK-2918)

    private string CommandTextOf(Expression<Func<Product, bool>> predicate) =>
        CommandTextOnly(_context.Products.AsExpandable().Where(predicate).ToQueryString());

    private Task<List<int>> IdsOf(Expression<Func<Product, bool>> predicate, bool expand = false) =>
        (expand ? _context.Products.AsExpandable() : _context.Products)
        .Where(predicate).Select(p => p.Id).ToListAsync();

    /// <summary>
    ///     The raw <c>DynamicAnd(expression, values)</c> overload on <see cref="ExpressionStarter{T}" /> binds its
    ///     <c>@0</c> value as a parameter: two values give byte-identical command text without the value's digits.
    /// </summary>
    [Fact]
    public void RawDynamicAnd_OnExpressionStarter_DifferentValues_ProduceIdenticalCommandText()
    {
        // Act
        var sql1 = CommandTextOf(PredicateBuilder.New<Product>(p => p.IsActive).DynamicAnd("Price > @0", 100m));
        var sql2 = CommandTextOf(PredicateBuilder.New<Product>(p => p.IsActive).DynamicAnd("Price > @0", 250m));

        // Assert
        sql1.ShouldBe(sql2);
        sql1.ShouldNotContain("100");
    }

    /// <summary>The raw <c>DynamicOr</c> overload on <see cref="ExpressionStarter{T}" /> binds its value as a parameter.</summary>
    [Fact]
    public void RawDynamicOr_OnExpressionStarter_DifferentValues_ProduceIdenticalCommandText()
    {
        // Act
        var sql1 = CommandTextOf(PredicateBuilder.New<Product>(p => p.IsActive).DynamicOr("Price > @0", 100m));
        var sql2 = CommandTextOf(PredicateBuilder.New<Product>(p => p.IsActive).DynamicOr("Price > @0", 250m));

        // Assert
        sql1.ShouldBe(sql2);
        sql1.ShouldNotContain("100");
    }

    /// <summary>The raw <c>DynamicAnd</c> overload on <see cref="Expression{TDelegate}" /> binds its value as a parameter.</summary>
    [Fact]
    public void RawDynamicAnd_OnExpressionFunc_DifferentValues_ProduceIdenticalCommandText()
    {
        // Arrange
        Expression<Func<Product, bool>> baseExpr = p => p.IsActive;

        // Act
        var sql1 = CommandTextOf(baseExpr.DynamicAnd("Price > @0", 100m));
        var sql2 = CommandTextOf(baseExpr.DynamicAnd("Price > @0", 250m));

        // Assert
        sql1.ShouldBe(sql2);
        sql1.ShouldNotContain("100");
    }

    /// <summary>The raw <c>DynamicOr</c> overload on <see cref="Expression{TDelegate}" /> binds its value as a parameter.</summary>
    [Fact]
    public void RawDynamicOr_OnExpressionFunc_DifferentValues_ProduceIdenticalCommandText()
    {
        // Arrange
        Expression<Func<Product, bool>> baseExpr = p => p.IsActive;

        // Act
        var sql1 = CommandTextOf(baseExpr.DynamicOr("Price > @0", 100m));
        var sql2 = CommandTextOf(baseExpr.DynamicOr("Price > @0", 250m));

        // Assert
        sql1.ShouldBe(sql2);
        sql1.ShouldNotContain("100");
    }

    /// <summary>A string <c>@0</c> (brief §6a D2) is bound as a parameter too, not inlined as a quoted literal.</summary>
    [Fact]
    public void RawDynamicAnd_StringValue_DifferentValues_ProduceIdenticalCommandText()
    {
        // Act
        var sql1 = CommandTextOf(PredicateBuilder.New<Product>(true).DynamicAnd("Name.Contains(@0)", "widget"));
        var sql2 = CommandTextOf(PredicateBuilder.New<Product>(true).DynamicAnd("Name.Contains(@0)", "gadget"));

        // Assert
        sql1.ShouldBe(sql2);
        sql1.ShouldNotContain("widget");
    }

    /// <summary>Rows from a raw numeric <c>@0</c> match the hand-written predicate (rule R3).</summary>
    [Fact]
    public async Task RawDynamicAnd_NumericValue_ReturnsSameRowsAsTypedPredicate()
    {
        // Act
        var viaRaw = await IdsOf(PredicateBuilder.New<Product>(true).DynamicAnd("Price > @0", 100m), expand: true);
        var viaTyped = await IdsOf(p => p.Price > 100m);

        // Assert
        viaTyped.ShouldNotBeEmpty();
        viaRaw.ShouldBe(viaTyped, ignoreOrder: true);
    }

    /// <summary>Rows from a raw string <c>@0</c> match the hand-written predicate (brief §6a D2, rule R3).</summary>
    [Fact]
    public async Task RawDynamicAnd_StringValue_ReturnsSameRowsAsTypedPredicate()
    {
        // Arrange — a fragment of a seeded name, so the filter matches at least one row
        var fragment = (await _context.Products.OrderBy(p => p.Id).Select(p => p.Name).FirstAsync())[..3];

        // Act
        var viaRaw = await IdsOf(PredicateBuilder.New<Product>(true).DynamicAnd("Name.Contains(@0)", fragment),
            expand: true);
        var viaTyped = await IdsOf(p => p.Name.Contains(fragment));

        // Assert
        viaTyped.ShouldNotBeEmpty();
        viaRaw.ShouldBe(viaTyped, ignoreOrder: true);
    }

    /// <summary>
    ///     A literal written into the expression text itself, with no <c>@N</c>, still translates and returns the
    ///     same rows (brief §6a D3).
    /// </summary>
    [Fact]
    public async Task RawDynamicAnd_LiteralInExpressionText_ReturnsSameRowsAsTypedPredicate()
    {
        // Act
        var viaRaw = await IdsOf(PredicateBuilder.New<Product>(true).DynamicAnd("Price > 100 && Name != \"x\""),
            expand: true);
        var viaTyped = await IdsOf(p => p.Price > 100m && p.Name != "x");

        // Assert
        viaTyped.ShouldNotBeEmpty();
        viaRaw.ShouldBe(viaTyped, ignoreOrder: true);
    }

    /// <summary>A <see langword="null" /> <c>@0</c> still translates and returns the same rows (brief §6a D4).</summary>
    [Fact]
    public async Task RawDynamicAnd_NullValue_ReturnsSameRowsAsTypedPredicate()
    {
        // Act
        var viaRaw = await IdsOf(PredicateBuilder.New<Product>(true).DynamicAnd("Name != @0", new object?[] { null }),
            expand: true);
        var viaTyped = await IdsOf(p => p.Name != null);

        // Assert
        viaTyped.ShouldNotBeEmpty();
        viaRaw.ShouldBe(viaTyped, ignoreOrder: true);
    }

    /// <summary>
    ///     A fractional literal in the text is a <see langword="double" /> that Dynamic LINQ promotes to the
    ///     <see langword="decimal" /> member; the promotion must survive parameterization (brief §6a D6).
    /// </summary>
    [Fact]
    public async Task RawDynamicAnd_FractionalLiteralInExpressionText_ReturnsSameRowsAsTypedPredicate()
    {
        // Act
        var viaRaw = await IdsOf(PredicateBuilder.New<Product>(true).DynamicAnd("Price > 100.5"), expand: true);
        var viaTyped = await IdsOf(p => p.Price > 100.5m);

        // Assert
        viaTyped.ShouldNotBeEmpty();
        viaRaw.ShouldBe(viaTyped, ignoreOrder: true);
    }

    /// <summary>A fractional literal inside an OR with a string literal keeps its promotion (brief §6a D6).</summary>
    [Fact]
    public async Task RawDynamicAnd_FractionalLiteralInOrExpression_ReturnsSameRowsAsTypedPredicate()
    {
        // Act
        var viaRaw = await IdsOf(PredicateBuilder.New<Product>(true).DynamicAnd("Name == \"x\" || Price < 500.5"),
            expand: true);
        var viaTyped = await IdsOf(p => p.Name == "x" || p.Price < 500.5m);

        // Assert
        viaTyped.ShouldNotBeEmpty();
        viaRaw.ShouldBe(viaTyped, ignoreOrder: true);
    }

    /// <summary>
    ///     A <see langword="double" /> <c>@0</c> compared with a <see langword="decimal" /> member returns the same
    ///     rows as the typed predicate (brief §6a D6).
    /// </summary>
    [Fact]
    public async Task RawDynamicAnd_DoubleValue_ReturnsSameRowsAsTypedPredicate()
    {
        // Act
        var viaRaw = await IdsOf(PredicateBuilder.New<Product>(true).DynamicAnd("Price > @0", 100.5d), expand: true);
        var viaTyped = await IdsOf(p => p.Price > 100.5m);

        // Assert
        viaTyped.ShouldNotBeEmpty();
        viaRaw.ShouldBe(viaTyped, ignoreOrder: true);
    }

    /// <summary>A promoted <see langword="double" /> <c>@0</c> is still bound as a parameter (brief §6a D6).</summary>
    [Fact]
    public void RawDynamicAnd_DoubleValue_DifferentValues_ProduceIdenticalCommandText()
    {
        // Act
        var sql1 = CommandTextOf(PredicateBuilder.New<Product>(true).DynamicAnd("Price > @0", 100.5d));
        var sql2 = CommandTextOf(PredicateBuilder.New<Product>(true).DynamicAnd("Price > @0", 250.5d));

        // Assert
        sql1.ShouldBe(sql2);
        sql1.ShouldNotContain("100.5");
    }

    #endregion
}
