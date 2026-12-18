using FluentValidation.Results;
using Microsoft.Extensions.DependencyInjection;

namespace FluentValidation.Extensions.Tests.Fixtures;

/// <summary>
///     Drives the guard through its public surface: a ServiceCollection set up with
///     <see cref="InputSafetyGuardServiceCollectionExtensions.AddInputSafetyGuard" />, then the
///     <see cref="IValidator{T}" /> it resolves.
/// </summary>
public static class GuardProbe
{
    public const string Script = "<script>alert(1)</script>";

    public static ValidationResult Validate<T>(T request, Action<IServiceCollection>? arrange = null)
    {
        var services = new ServiceCollection();
        arrange?.Invoke(services);
        services.AddInputSafetyGuard(typeof(GuardProbe).Assembly);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IValidator<T>>().Validate(request);
    }
}
