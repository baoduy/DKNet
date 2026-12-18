// <copyright file="InputSafetyGuardValidator.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using FluentValidation;
using FluentValidation.Results;

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     The <see cref="IValidator{T}" /> registered for a type marked with <see cref="InputSafetyGuardAttribute" />:
///     runs the guard walk, then every validator the host had registered for <typeparamref name="T" />, and returns
///     all failures in one result, the guard's first.
/// </summary>
/// <typeparam name="T">The marked request type.</typeparam>
internal sealed class InputSafetyGuardValidator<T> : AbstractValidator<T>
{
    private readonly bool _checkSqlPatterns;

    /// <summary>Initializes a new instance of the <see cref="InputSafetyGuardValidator{T}" /> class.</summary>
    /// <param name="innerValidators">The validators the host registered for <typeparamref name="T" />.</param>
    /// <param name="checkSqlPatterns">Whether every string is also checked for SQL-injection patterns.</param>
    public InputSafetyGuardValidator(IEnumerable<IValidator<T>> innerValidators, bool checkSqlPatterns)
    {
        _checkSqlPatterns = checkSqlPatterns;
        foreach (var inner in innerValidators)
            Include(inner);
    }

    /// <inheritdoc />
    protected override bool PreValidate(ValidationContext<T> context, ValidationResult result)
    {
        // A null model is left to FluentValidation, which refuses it with its own exception.
        if (context.InstanceToValidate is null)
            return true;

        // Added before any rule runs, so the guard's failures come first in the shared failure list.
        foreach (var failure in InputSafetyGuardWalker.Walk(context.InstanceToValidate, _checkSqlPatterns))
            context.AddFailure(failure);
        return true;
    }
}
