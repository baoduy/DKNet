// <copyright file="InputSafetyGuardServiceCollectionExtensions.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Reflection;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     Registers the input-safety guard for request types marked with <see cref="InputSafetyGuardAttribute" />.
/// </summary>
public static class InputSafetyGuardServiceCollectionExtensions
{
    /// <summary>
    ///     Registers the input-safety guard for every type in <paramref name="assemblies" /> marked with
    ///     <see cref="InputSafetyGuardAttribute" />: the guard replaces the type's <see cref="IValidator{T}" />
    ///     registrations and runs them after its own check, so both sets of failures come back in one result.
    ///     Unmarked types are not touched.
    /// </summary>
    /// <remarks>
    ///     Call it once, after the host's <c>AddValidatorsFrom…</c> calls: a validator registered for a marked type
    ///     after this call replaces the guard instead of joining it.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="assemblies">The assemblies to scan for marked types.</param>
    /// <returns>The same <see cref="IServiceCollection" />, for chaining.</returns>
    public static IServiceCollection AddInputSafetyGuard(this IServiceCollection services, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);

        var marked = assemblies.SelectMany(a => a.GetTypes())
            .Where(t => !t.ContainsGenericParameters)
            .Select(t => (Type: t, Mark: t.GetCustomAttribute<InputSafetyGuardAttribute>(false)))
            .Where(t => t.Mark is not null);
        foreach (var (requestType, mark) in marked)
        {
            var serviceType = typeof(IValidator<>).MakeGenericType(requestType);
            var inners = services.Where(d => d.ServiceType == serviceType && !IsKeyed(d)).ToList();
            foreach (var inner in inners)
                services.Remove(inner);

            var guardType = typeof(InputSafetyGuardValidator<>).MakeGenericType(requestType);
            services.AddScoped(serviceType, provider =>
            {
                var validators = Array.CreateInstance(serviceType, inners.Count);
                for (var i = 0; i < inners.Count; i++)
                    validators.SetValue(Create(provider, inners[i]), i);
                return Activator.CreateInstance(guardType, validators, mark!.CheckSqlPatterns)!;
            });
        }

        return services;
    }

    /// <summary>
    ///     Registers the input-safety guard for every concrete type in <paramref name="assemblies" /> that
    ///     <paramref name="selector" /> selects, with the settings of <paramref name="options" />, and for every type
    ///     there marked with <see cref="InputSafetyGuardAttribute" />, with the attribute's settings.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="selector">The rule that selects the types to guard.</param>
    /// <param name="options">The settings for selected unmarked types; <see langword="null" /> uses the defaults.</param>
    /// <param name="assemblies">The assemblies to scan.</param>
    /// <returns>The same <see cref="IServiceCollection" />, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="selector" /> is <see langword="null" />.</exception>
    public static IServiceCollection AddInputSafetyGuard(
        this IServiceCollection services,
        Func<Type, bool> selector,
        InputSafetyGuardOptions? options,
        params Assembly[] assemblies) =>
        throw new NotImplementedException();

    // The package builds against the DI abstractions FluentValidation brings (2.1), which predate keyed services;
    // the host runs a newer one, where reading a keyed descriptor's implementation throws. Keyed registrations are
    // not the type's validator, so they stay as they are.
    private static bool IsKeyed(ServiceDescriptor descriptor) =>
        descriptor.GetType().GetProperty("IsKeyedService")?.GetValue(descriptor) is true;

    // ponytail: an inner is rebuilt from its descriptor in the guard's scope, so a validator the host registered
    // as a singleton is created once per scope; validators are stateless, so only the allocation differs.
    private static object Create(IServiceProvider provider, ServiceDescriptor descriptor) =>
        descriptor.ImplementationInstance
        ?? descriptor.ImplementationFactory?.Invoke(provider)
        ?? ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType!);
}
