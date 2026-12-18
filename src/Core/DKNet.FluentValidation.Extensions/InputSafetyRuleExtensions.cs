// <copyright file="InputSafetyRuleExtensions.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using FluentValidation;

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     The input-safety rules. Each rule lets an empty or missing value pass.
/// </summary>
public static class InputSafetyRuleExtensions
{
    /// <summary>Refuses a value that holds script markup.</summary>
    /// <typeparam name="T">The validated type.</typeparam>
    /// <param name="ruleBuilder">The rule builder.</param>
    /// <returns>The rule builder options.</returns>
    public static IRuleBuilderOptions<T, string?> NoScriptMarkup<T>(this IRuleBuilder<T, string?> ruleBuilder) =>
        throw new NotImplementedException();

    /// <summary>Refuses a value that holds an SQL-injection pattern.</summary>
    /// <typeparam name="T">The validated type.</typeparam>
    /// <param name="ruleBuilder">The rule builder.</param>
    /// <returns>The rule builder options.</returns>
    public static IRuleBuilderOptions<T, string?> NoSqlInjectionPatterns<T>(this IRuleBuilder<T, string?> ruleBuilder) =>
        throw new NotImplementedException();

    /// <summary>Refuses a value that holds an unsafe character.</summary>
    /// <typeparam name="T">The validated type.</typeparam>
    /// <param name="ruleBuilder">The rule builder.</param>
    /// <returns>The rule builder options.</returns>
    public static IRuleBuilderOptions<T, string?> NoUnsafeCharacters<T>(this IRuleBuilder<T, string?> ruleBuilder) =>
        throw new NotImplementedException();

    /// <summary>Accepts only ASCII letters, digits, <c>_</c>, <c>.</c> and <c>-</c>.</summary>
    /// <typeparam name="T">The validated type.</typeparam>
    /// <param name="ruleBuilder">The rule builder.</param>
    /// <returns>The rule builder options.</returns>
    public static IRuleBuilderOptions<T, string?> ValidIdentifier<T>(this IRuleBuilder<T, string?> ruleBuilder) =>
        throw new NotImplementedException();

    /// <summary>Accepts only one of <paramref name="allowedValues" />, ignoring case.</summary>
    /// <typeparam name="T">The validated type.</typeparam>
    /// <param name="ruleBuilder">The rule builder.</param>
    /// <param name="allowedValues">The allowed values.</param>
    /// <returns>The rule builder options.</returns>
    public static IRuleBuilderOptions<T, string?> OneOf<T>(
        this IRuleBuilder<T, string?> ruleBuilder,
        IEnumerable<string> allowedValues) =>
        throw new NotImplementedException();

    /// <summary>Accepts only an officially assigned ISO 3166-1 alpha-2 code, in uppercase.</summary>
    /// <typeparam name="T">The validated type.</typeparam>
    /// <param name="ruleBuilder">The rule builder.</param>
    /// <returns>The rule builder options.</returns>
    public static IRuleBuilderOptions<T, string?> IsoCountryCode<T>(this IRuleBuilder<T, string?> ruleBuilder) =>
        throw new NotImplementedException();

    /// <summary>Accepts only <c>+</c> followed by 2 to 15 digits, where the first digit is not 0.</summary>
    /// <typeparam name="T">The validated type.</typeparam>
    /// <param name="ruleBuilder">The rule builder.</param>
    /// <returns>The rule builder options.</returns>
    public static IRuleBuilderOptions<T, string?> E164Phone<T>(this IRuleBuilder<T, string?> ruleBuilder) =>
        throw new NotImplementedException();

    /// <summary>Test seam: <see cref="NoScriptMarkup{T}(IRuleBuilder{T, string?})" /> with its own time limit.</summary>
    /// <typeparam name="T">The validated type.</typeparam>
    /// <param name="ruleBuilder">The rule builder.</param>
    /// <param name="matchTimeout">The time limit of one check.</param>
    /// <returns>The rule builder options.</returns>
    internal static IRuleBuilderOptions<T, string?> NoScriptMarkup<T>(
        this IRuleBuilder<T, string?> ruleBuilder,
        TimeSpan matchTimeout) =>
        throw new NotImplementedException();

    /// <summary>Test seam: <see cref="NoSqlInjectionPatterns{T}(IRuleBuilder{T, string?})" /> with its own time limit.</summary>
    /// <typeparam name="T">The validated type.</typeparam>
    /// <param name="ruleBuilder">The rule builder.</param>
    /// <param name="matchTimeout">The time limit of one check.</param>
    /// <returns>The rule builder options.</returns>
    internal static IRuleBuilderOptions<T, string?> NoSqlInjectionPatterns<T>(
        this IRuleBuilder<T, string?> ruleBuilder,
        TimeSpan matchTimeout) =>
        throw new NotImplementedException();
}
