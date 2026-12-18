// <copyright file="InputSafetyErrorCodes.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     The stable error codes the input-safety rules and the request guard set on a validation failure.
/// </summary>
public static class InputSafetyErrorCodes
{
    /// <summary>The value holds script markup.</summary>
    public const string ScriptMarkup = "input.script-markup";

    /// <summary>The value holds an SQL-injection pattern.</summary>
    public const string SqlPattern = "input.sql-pattern";

    /// <summary>The value holds an unsafe character.</summary>
    public const string UnsafeCharacters = "input.unsafe-characters";

    /// <summary>The value is not a valid identifier.</summary>
    public const string InvalidIdentifier = "input.invalid-identifier";

    /// <summary>The value is not one of the allowed values.</summary>
    public const string ValueNotAllowed = "input.value-not-allowed";

    /// <summary>The value is not an officially assigned ISO 3166-1 alpha-2 country code.</summary>
    public const string InvalidCountryCode = "input.invalid-country-code";

    /// <summary>The value is not an E.164 phone number.</summary>
    public const string InvalidPhone = "input.invalid-phone";

    /// <summary>The request is nested more than 16 levels deep.</summary>
    public const string TooDeep = "input.too-deep";
}
