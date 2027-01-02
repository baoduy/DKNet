// <copyright file="InputSafetyGuardServiceCollectionExtensions.cs" company="https://drunkcoding.net">
// Copyright (c) https://drunkcoding.net. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// </copyright>

using System.Reflection;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace DKNet.FluentValidation.Extensions;

/// <summary>
///     Registers the input-safety guard for request types marked with <see cref="InputSafetyGuardAttribute" />, or
///     selected by a host rule.
/// </summary>
/// <remarks>
///     <para>
///         Each type is guarded once, whatever mix of calls the host makes and however often. A later call keeps the
///         earlier guard's validators and adds the validators registered since, after the guard's own check.
///     </para>
///     <para>
///         Call it after the host's <c>AddValidatorsFrom…</c> calls: a validator registered for a guarded type after
///         the last call replaces the guard instead of joining it. Keyed validators are never touched.
///     </para>
/// </remarks>
public static class InputSafetyGuardServiceCollectionExtensions
{
    /// <summary>
    ///     Registers the input-safety guard for every type in <paramref name="assemblies" /> marked with
    ///     <see cref="InputSafetyGuardAttribute" />, with the attribute's settings: the guard replaces the type's
    ///     <see cref="IValidator{T}" /> registrations and runs them after its own check, so both sets of failures
    ///     come back in one result. Unmarked types are not touched.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="assemblies">The assemblies to scan for marked types.</param>
    /// <returns>The same <see cref="IServiceCollection" />, for chaining.</returns>
    public static IServiceCollection AddInputSafetyGuard(this IServiceCollection services, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddGuards(_ => false, new InputSafetyGuardOptions(), assemblies);
    }

    /// <summary>
    ///     Registers the input-safety guard for every concrete type in <paramref name="assemblies" /> that
    ///     <paramref name="selector" /> selects, with the settings of <paramref name="options" />, and for every type
    ///     there marked with <see cref="InputSafetyGuardAttribute" />, with the attribute's settings. Interfaces,
    ///     abstract types and open generic types are never selected.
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
        params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(selector);
        return services.AddGuards(selector, options ?? new InputSafetyGuardOptions(), assemblies);
    }

    private static IServiceCollection AddGuards(
        this IServiceCollection services,
        Func<Type, bool> selector,
        InputSafetyGuardOptions options,
        Assembly[] assemblies)
    {
        // One distinct list: marked types (today's filter) with the attribute's setting, plus selected concrete
        // unmarked types with the call's setting. Interfaces are abstract too.
        var guarded = assemblies.Distinct().SelectMany(a => a.GetTypes())
            .Where(t => !t.ContainsGenericParameters)
            .Select(t => (Type: t, Mark: t.GetCustomAttribute<InputSafetyGuardAttribute>(false)))
            .Where(t => t.Mark is not null || (!t.Type.IsAbstract && selector(t.Type)));
        foreach (var (requestType, mark) in guarded)
        {
            var serviceType = typeof(IValidator<>).MakeGenericType(requestType);
            var registered = services.Where(d => d.ServiceType == serviceType && !IsKeyed(d)).ToList();
            var earlier = registered.Select(d => d.ImplementationFactory?.Target).OfType<Guard>().ToList();

            // The earlier guards' validators first, then every validator registered since; never a guard itself.
            var inners = earlier.SelectMany(g => g.Inners)
                .Concat(registered.Where(d => d.ImplementationFactory?.Target is not Guard))
                .ToList();
            var checkSql = mark?.CheckSqlPatterns ?? (options.CheckSqlPatterns || earlier.Any(g => g.CheckSql));
            foreach (var descriptor in registered)
                services.Remove(descriptor);

            var guard = new Guard(serviceType, requestType, inners, checkSql);
            services.Add(new ServiceDescriptor(serviceType, guard.CreateGuard, ServiceLifetime.Scoped));
        }

        return services;
    }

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

    /// <summary>
    ///     One registered guard. Its descriptor's factory is <see cref="CreateGuard(IServiceProvider)" />, so a later call
    ///     finds the guard through the factory's target and merges into it instead of wrapping it.
    /// </summary>
    private sealed class Guard(Type serviceType, Type requestType, List<ServiceDescriptor> inners, bool checkSql)
    {
        public List<ServiceDescriptor> Inners { get; } = inners;

        public bool CheckSql { get; } = checkSql;

        public object CreateGuard(IServiceProvider provider)
        {
            var validators = Array.CreateInstance(serviceType, Inners.Count);
            for (var i = 0; i < Inners.Count; i++)
                validators.SetValue(InputSafetyGuardServiceCollectionExtensions.Create(provider, Inners[i]), i);
            return Activator.CreateInstance(
                typeof(InputSafetyGuardValidator<>).MakeGenericType(requestType), validators, CheckSql)!;
        }
    }
}
