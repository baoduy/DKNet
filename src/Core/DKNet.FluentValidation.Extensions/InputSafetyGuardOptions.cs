// <copyright file="InputSafetyGuardOptions.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     Settings of one rule-based input-safety guard registration. They apply only to the types the rule selects
///     that carry no <see cref="InputSafetyGuardAttribute" />; a marked type keeps its attribute's settings.
/// </summary>
public sealed class InputSafetyGuardOptions
{
    /// <summary>
    ///     Gets a value indicating whether every string is also checked for SQL-injection patterns. Defaults to
    ///     <see langword="true" />. When several registrations select the same type, the check runs if any of them
    ///     turns it on.
    /// </summary>
    public bool CheckSqlPatterns { get; init; } = true;
}
