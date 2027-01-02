// <copyright file="TryConvertEnumTests.cs" company="https://drunkcoding.net">
// Copyright (c) 2025 Steven Hoang. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using DKNet.EfCore.Specifications.Dynamics;

namespace EfCore.Specifications.Tests.Dynamics;

/// <summary>
///     Pins <c>TryConvertEnum</c>'s result for every input class a dynamic filter can hand it: a member name in
///     any case, a numeric string, an unknown or empty name, a non-string value, null and a nullable enum type.
/// </summary>
public class TryConvertEnumTests
{
    #region Methods

    [Theory]
    [InlineData(typeof(OrderStatus), "Shipped", true, OrderStatus.Shipped)]
    [InlineData(typeof(OrderStatus), "shipped", true, OrderStatus.Shipped)]
    [InlineData(typeof(OrderStatus), "2", true, OrderStatus.Shipped)]
    [InlineData(typeof(OrderStatus), "Unknown", false, null)]
    [InlineData(typeof(OrderStatus), "", false, null)]
    [InlineData(typeof(OrderStatus), 2, true, OrderStatus.Shipped)]
    [InlineData(typeof(OrderStatus), null, false, null)]
    [InlineData(typeof(OrderStatus?), "delivered", true, OrderStatus.Delivered)]
    [InlineData(typeof(OrderStatus?), null, false, null)]
    public void TryConvertEnum_ForEachInputClass_ReturnsExpectedResultAndValue(
        Type enumType,
        object? value,
        bool expectedResult,
        object? expectedValue)
    {
        // Act
        var result = enumType.TryConvertEnum(value, out var converted);

        // Assert
        result.ShouldBe(expectedResult);
        converted.ShouldBe(expectedValue);
    }

    #endregion
}
