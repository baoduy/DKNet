using System.Reflection;
using FluentValidation.Results;
using Microsoft.Extensions.DependencyInjection;
using static FluentValidation.Extensions.Tests.Fixtures.GuardProbe;

namespace FluentValidation.Extensions.Tests.Guard;

/// <summary>
///     DRK-2757 §5 @unit scenarios: the guard registered by a selection rule
///     (<c>AddInputSafetyGuard(selector, options, assemblies)</c>). Each test builds its own ServiceCollection, so the
///     existing <see cref="GuardProbe" /> keeps the existing call only (brief §7 slice note 1).
/// </summary>
public class InputSafetyGuardSelectionTests
{
    private const string DropTable = "DROP TABLE Customers";
    private const string OrOneEqualsOne = "x' OR 1=1";
    private const string AmountTooLow = "transfer.amount-too-low";

    private static readonly Assembly Here = typeof(SelectionRules).Assembly;

    // Scenario Outline: The guard checks every string of a selected command
    [Theory]
    [InlineData(true, Script, "input.script-markup")]
    [InlineData(true, DropTable, "input.sql-pattern")]
    [InlineData(true, "Rent for December", null)]
    [InlineData(false, OrOneEqualsOne, null)]
    [InlineData(false, Script, "input.script-markup")]
    public void TheGuardChecksEveryStringOfASelectedCommand(bool sqlCheck, string note, string? expectedCode) =>
        Validate(
                new CreateTransfer(note, 10.00m),
                s => s.AddInputSafetyGuard(
                    SelectionRules.EverySlimBusCommand,
                    new InputSafetyGuardOptions { CheckSqlPatterns = sqlCheck },
                    Here))
            .ShouldHaveOutcome(note, expectedCode, "Note");

    // Scenario: The SQL check is on when the host gives no settings
    [Fact]
    public void TheSqlCheckIsOnWhenTheHostGivesNoSettings() =>
        Validate(
                new CreateTransfer(OrOneEqualsOne, 10.00m),
                s => s.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here))
            .ShouldHaveOutcome(OrOneEqualsOne, "input.sql-pattern", "Note");

    // Scenario Outline: A marked type keeps its own settings in the new call
    // ImportTicketRequest is marked with the SQL check off.
    [Theory]
    [InlineData(true, DropTable, null)]
    [InlineData(false, DropTable, null)]
    [InlineData(false, Script, "input.script-markup")]
    public void AMarkedTypeKeepsItsOwnSettingsInTheNewCall(bool selects, string body, string? expectedCode) =>
        Validate(
                new ImportTicketRequest { Body = body },
                s => s.AddInputSafetyGuard(
                    t => selects && t == typeof(ImportTicketRequest),
                    new InputSafetyGuardOptions { CheckSqlPatterns = true },
                    Here))
            .ShouldHaveOutcome(body, expectedCode, "Body");

    // Scenario Outline: Each type is guarded once whatever calls the host makes
    [Theory]
    [InlineData("the existing call and the new call")]
    [InlineData("the new call twice")]
    [InlineData("the existing call twice")]
    public void EachTypeIsGuardedOnceWhateverCallsTheHostMakes(string calls) =>
        Validate(
                new MarkedCreateTransfer(DropTable),
                s =>
                {
                    switch (calls)
                    {
                        case "the existing call and the new call":
                            s.AddInputSafetyGuard(Here);
                            s.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);
                            break;
                        case "the new call twice":
                            s.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);
                            s.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);
                            break;
                        case "the existing call twice":
                            s.AddInputSafetyGuard(Here);
                            s.AddInputSafetyGuard(Here);
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(calls), calls, null);
                    }
                })
            .ShouldHaveOutcome(DropTable, "input.sql-pattern", "Note");

    // Scenario Outline: Only concrete types are guarded
    [Theory]
    [InlineData("an interface", typeof(ICommandMarker), false)]
    [InlineData("an abstract record", typeof(TransferCommandBase), false)]
    [InlineData("an open generic type", typeof(BulkCommand<>), false)]
    [InlineData("a record", typeof(CreateTransfer), true)]
    [InlineData("a struct", typeof(PingCommand), true)]
    public void OnlyConcreteTypesAreGuarded(string kind, Type type, bool guarded)
    {
        SelectionRules.EverySlimBusCommand(type).ShouldBeTrue($"the rule selects {kind}");
        var services = new ServiceCollection();

        services.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);

        services.Any(d => ValidatesType(d, type)).ShouldBe(guarded, kind);
        if (!guarded)
            return;

        // The guard is the only validator registered, so a refused script proves it is the one resolved.
        object sample = type == typeof(PingCommand)
            ? new PingCommand { Note = Script }
            : new CreateTransfer(Script, 10.00m);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var validator = (IValidator)scope.ServiceProvider.GetRequiredService(typeof(IValidator<>).MakeGenericType(type));
        validator.Validate(new ValidationContext<object>(sample))
            .ShouldHaveOutcome(Script, "input.script-markup", "Note");
    }

    // Scenario: A type the rule does not select keeps its own validator
    [Fact]
    public void ATypeTheRuleDoesNotSelectKeepsItsOwnValidator()
    {
        SelectionRules.EverySlimBusCommand(typeof(GetTransfers)).ShouldBeFalse();
        var services = new ServiceCollection();
        services.AddScoped<IValidator<GetTransfers>, GetTransfersValidator>();

        services.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);

        services.Single(d => d.ServiceType == typeof(IValidator<GetTransfers>))
            .ImplementationType.ShouldBe(typeof(GetTransfersValidator));
        Resolve(services, new GetTransfers(Script, 0)).Errors.Select(e => (e.PropertyName, e.ErrorCode))
            .ShouldBe([("Page", "transfers.page-invalid")]);
    }

    // Scenario: A missing rule is refused
    [Fact]
    public void AMissingRuleIsRefused() =>
        Should.Throw<ArgumentNullException>(() =>
            new ServiceCollection().AddInputSafetyGuard((Func<Type, bool>)null!, null, Here));

    // Scenario: A call with no assemblies guards nothing
    [Fact]
    public void ACallWithNoAssembliesGuardsNothing()
    {
        var services = new ServiceCollection();
        services.AddScoped<IValidator<CreateTransfer>, AmountValidator>();

        services.AddInputSafetyGuard(_ => true, null);

        services.Single(d => d.ServiceType == typeof(IValidator<CreateTransfer>))
            .ImplementationType.ShouldBe(typeof(AmountValidator));
        Resolve(services, new CreateTransfer(DropTable, -5.00m)).Errors.Select(e => (e.PropertyName, e.ErrorCode))
            .ShouldBe([("Amount", AmountTooLow)]);
    }

    // Scenario Outline: A free-text property marked exempt is skipped
    [Theory]
    [InlineData("record", "CreateTransfer")]
    [InlineData("struct", "PingCommand")]
    public void AFreeTextPropertyMarkedExemptIsSkipped(string kind, string type)
    {
        Action<IServiceCollection> register = s => s.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);

        var result = kind switch
        {
            "record" => Validate(new CreateTransferWithExemptNote(DropTable), register),
            "struct" => Validate(new PingCommandWithExemptNote { Note = DropTable }, register),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, type)
        };

        result.ShouldHaveOutcome(DropTable, null);
    }

    // Scenario Outline: The stricter SQL setting wins when 2 calls select the same type
    [Theory]
    [InlineData(false, true, "input.sql-pattern")]
    [InlineData(true, false, "input.sql-pattern")]
    [InlineData(false, false, null)]
    public void TheStricterSqlSettingWinsWhen2CallsSelectTheSameType(bool first, bool second, string? expectedCode) =>
        Validate(
                new CreateTransfer(OrOneEqualsOne, 10.00m),
                s =>
                {
                    s.AddInputSafetyGuard(
                        t => t == typeof(CreateTransfer), new InputSafetyGuardOptions { CheckSqlPatterns = first }, Here);
                    s.AddInputSafetyGuard(
                        t => t == typeof(CreateTransfer), new InputSafetyGuardOptions { CheckSqlPatterns = second }, Here);
                })
            .ShouldHaveOutcome(OrOneEqualsOne, expectedCode, "Note");

    // Scenario: A validator registered between 2 guard calls joins the guard
    [Fact]
    public void AValidatorRegisteredBetween2GuardCallsJoinsTheGuard() =>
        Validate(
                new CreateTransfer(DropTable, -5.00m),
                s =>
                {
                    s.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);
                    s.AddScoped<IValidator<CreateTransfer>, AmountValidator>();
                    s.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);
                })
            .Errors.Select(e => (e.PropertyName, e.ErrorCode))
            .ShouldBe([("Note", "input.sql-pattern"), ("Amount", AmountTooLow)]);

    // Scenario: A validator registered after the last guard call replaces the guard
    [Fact]
    public void AValidatorRegisteredAfterTheLastGuardCallReplacesTheGuard() =>
        Validate(
                new CreateTransfer(DropTable, -5.00m),
                s =>
                {
                    s.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);
                    s.AddScoped<IValidator<CreateTransfer>, AmountValidator>();
                })
            .Errors.Select(e => (e.PropertyName, e.ErrorCode))
            .ShouldBe([("Amount", AmountTooLow)]);

    // Scenario: The guard's failures come before the host's own failures
    [Fact]
    public void TheGuardsFailuresComeBeforeTheHostsOwnFailures() =>
        Validate(
                new CreateTransfer(Script, -5.00m),
                s =>
                {
                    s.AddScoped<IValidator<CreateTransfer>, AmountValidator>();
                    s.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);
                })
            .Errors.Select(e => (e.PropertyName, e.ErrorCode))
            .ShouldBe([("Note", "input.script-markup"), ("Amount", AmountTooLow)]);

    // Scenario: A keyed validator stays outside the guard
    [Fact]
    public void AKeyedValidatorStaysOutsideTheGuard()
    {
        var audit = new AuditValidator();
        var services = new ServiceCollection();
        services.AddKeyedSingleton<IValidator<CreateTransfer>>("audit", audit);

        services.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, Here);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredKeyedService<IValidator<CreateTransfer>>("audit").ShouldBeSameAs(audit);
        scope.ServiceProvider.GetRequiredService<IValidator<CreateTransfer>>()
            .Validate(new CreateTransfer(Script, 10.00m))
            .Errors.Select(e => e.ErrorCode).ShouldBe(["input.script-markup"]);
    }

    /// <summary>A fresh ServiceCollection set up by <paramref name="register" />, then the validator it resolves.</summary>
    private static ValidationResult Validate<T>(T request, Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        register(services);
        return Resolve(services, request);
    }

    private static ValidationResult Resolve<T>(IServiceCollection services, T request)
    {
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IValidator<T>>().Validate(request);
    }

    /// <summary>Whether <paramref name="descriptor" /> registers an <see cref="IValidator{T}" /> of <paramref name="type" />.</summary>
    private static bool ValidatesType(ServiceDescriptor descriptor, Type type)
    {
        if (!descriptor.ServiceType.IsGenericType
            || descriptor.ServiceType.GetGenericTypeDefinition() != typeof(IValidator<>))
            return false;
        var validated = descriptor.ServiceType.GetGenericArguments()[0];
        return validated == type || (validated.IsGenericType && validated.GetGenericTypeDefinition() == type);
    }

    /// <summary>The host's own validator: refuses an amount below 0.01 SGD.</summary>
    private sealed class AmountValidator : AbstractValidator<CreateTransfer>
    {
        public AmountValidator() => RuleFor(x => x.Amount).GreaterThanOrEqualTo(0.01m).WithErrorCode(AmountTooLow);
    }

    /// <summary>The host's keyed "audit" validator: always fails, so a run inside the guard would show.</summary>
    private sealed class AuditValidator : AbstractValidator<CreateTransfer>
    {
        public AuditValidator() => RuleFor(x => x.Note).Must(_ => false).WithErrorCode("audit");
    }
}
