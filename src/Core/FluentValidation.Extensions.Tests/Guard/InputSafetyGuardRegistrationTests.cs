using Microsoft.Extensions.DependencyInjection;

namespace FluentValidation.Extensions.Tests.Guard;

/// <summary>DRK-2757 Build additions to the rule-selected guard: input-domain rows with no spec scenario.</summary>
public class InputSafetyGuardRegistrationTests
{
    // §6a D5: the same assembly passed twice in one call still guards each type once.
    [Fact]
    public void TheSameAssemblyTwiceInOneCallGuardsEachTypeOnce()
    {
        var here = typeof(SelectionRules).Assembly;
        var services = new ServiceCollection();

        services.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, here, here);

        services.Count(d => d.ServiceType == typeof(IValidator<CreateTransfer>)).ShouldBe(1);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<IValidator<CreateTransfer>>()
            .Validate(new CreateTransfer("DROP TABLE Customers", 10.00m))
            .Errors.Select(e => (e.PropertyName, e.ErrorCode))
            .ShouldBe([("Note", "input.sql-pattern")]);
    }
}
