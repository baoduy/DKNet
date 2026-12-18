// <copyright file="InputSafetyGuardServiceCollectionExtensions.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     Registers the input-safety guard for request types marked with <see cref="InputSafetyGuardAttribute" />.
/// </summary>
public static class InputSafetyGuardServiceCollectionExtensions
{
    /// <summary>
    ///     Registers the input-safety guard for every type in <paramref name="assemblies" /> marked with
    ///     <see cref="InputSafetyGuardAttribute" />. Call it after the host's <c>AddValidatorsFrom…</c> calls.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="assemblies">The assemblies to scan for marked types.</param>
    /// <returns>The same <see cref="IServiceCollection" />, for chaining.</returns>
    public static IServiceCollection AddInputSafetyGuard(this IServiceCollection services, params Assembly[] assemblies) =>

        // Acceptance-test stub: registers nothing yet, so a host calling it still starts (DRK-2710).
        services;
}
