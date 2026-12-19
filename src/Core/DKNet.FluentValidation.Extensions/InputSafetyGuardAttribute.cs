// <copyright file="InputSafetyGuardAttribute.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     Marks a request type for the input-safety guard: every string in it is checked for script markup and, unless
///     <see cref="CheckSqlPatterns" /> is set to <see langword="false" />, for SQL-injection patterns.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class InputSafetyGuardAttribute : Attribute
{
    /// <summary>
    ///     Gets a value indicating whether the guard also checks every string for SQL-injection patterns.
    ///     Defaults to <see langword="true" />; set it to <see langword="false" /> to check script markup only.
    /// </summary>
    public bool CheckSqlPatterns { get; init; } = true;
}
