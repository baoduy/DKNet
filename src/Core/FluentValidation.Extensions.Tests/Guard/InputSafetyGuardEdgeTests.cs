using Microsoft.Extensions.DependencyInjection;
using static FluentValidation.Extensions.Tests.Fixtures.GuardProbe;

namespace FluentValidation.Extensions.Tests.Guard;

/// <summary>
///     Build-stage tests beyond the frozen ATs: walker edges (indexers, non-public getters, structs, inherited
///     exemption, list depth, dictionary index), both checks on one string, the async path, and how
///     AddInputSafetyGuard carries over each kind of existing registration.
/// </summary>
public class InputSafetyGuardEdgeTests
{
    [Fact]
    public void Guard_SecondDictionaryEntry_PathCarriesItsIndex() =>
        Validate(new GuardedOrder { Metadata = new() { ["a"] = "ok", ["b"] = Script } })
            .ShouldHaveOutcome(Script, "input.script-markup", "Metadata[1].Value");

    [Fact]
    public void Guard_ScriptAndSqlInOneString_BothFailuresInWalkOrder()
    {
        var result = Validate(new SqlGuardedOrder { Reference = "<script>x</script>'; DROP TABLE Users" });

        result.Errors.Select(e => (e.PropertyName, e.ErrorCode)).ShouldBe(
        [
            ("Reference", "input.script-markup"),
            ("Reference", "input.sql-pattern")
        ]);
    }

    [Fact]
    public void Guard_SqlCheckOn_StillChecksScriptMarkup() =>
        Validate(new SqlGuardedOrder { Reference = Script })
            .ShouldHaveOutcome(Script, "input.script-markup", "Reference");

    [Fact]
    public void Guard_IndexerNonPublicGetterStaticAndStruct_AreNotWalked() =>
        Validate(new OddShapes { Pair = new KeyValuePair<string, string>(Script, Script), Hidden = Script })
            .ShouldHaveOutcome(Script, null);

    [Fact]
    public void Guard_ExemptOnABaseProperty_AppliesToTheOverride() =>
        Validate(new DerivedUser { Password = Script }).ShouldHaveOutcome(Script, null);

    [Fact]
    public void Guard_ListsCountAsALevel_Accepted() =>
        Validate(Chain(8, Script)).ShouldHaveOutcome(
            Script,
            "input.script-markup",
            "Children[0].Children[0].Children[0].Children[0].Children[0].Children[0].Children[0].Note");

    [Fact]
    public void Guard_ListsCountAsALevel_ObjectAtLevel17_RefusedTooDeep() =>
        Validate(Chain(9, Script)).ShouldHaveOutcome(
            Script,
            "input.too-deep",
            "Children[0].Children[0].Children[0].Children[0].Children[0].Children[0].Children[0].Children[0]");

    [Fact]
    public void Guard_ReferenceCycle_StopsAtTheDepthLimit()
    {
        var order = new NestedOrder { Note = "ok" };
        order.Child = order;

        Validate(order).ShouldHaveOutcome(
            null,
            "input.too-deep",
            "Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child");
    }

    [Fact]
    public async Task Guard_ValidateAsyncThroughTheNonGenericContext_ReturnsGuardThenOwnFailures()
    {
        var services = new ServiceCollection();
        services.AddScoped<IValidator<CreateOrderRequest>, CreateOrderRequestValidator>();
        services.AddInputSafetyGuard(typeof(GuardProbe).Assembly);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var validator = (IValidator)scope.ServiceProvider.GetRequiredService<IValidator<CreateOrderRequest>>();

        var result = await validator.ValidateAsync(
            new ValidationContext<object>(new CreateOrderRequest { Reference = Script }),
            TestContext.Current.CancellationToken);

        result.Errors.Select(e => (e.PropertyName, e.ErrorCode)).ShouldBe(
        [
            ("Reference", "input.script-markup"),
            ("CustomerName", "order.customer-name-required")
        ]);
    }

    [Fact]
    public void AddInputSafetyGuard_InstanceFactoryAndTypeRegistrations_AllRunInRegistrationOrder()
    {
        var result = Validate(
            new CreateOrderRequest { Reference = Script },
            s =>
            {
                s.AddSingleton<IValidator<CreateOrderRequest>>(new CodeValidator("by-instance"));
                s.AddScoped<IValidator<CreateOrderRequest>>(_ => new CodeValidator("by-factory"));
                s.AddScoped<IValidator<CreateOrderRequest>, CreateOrderRequestValidator>();
            });

        result.Errors.Select(e => e.ErrorCode).ShouldBe(
            ["input.script-markup", "by-instance", "by-factory", "order.customer-name-required"]);
    }

    [Fact]
    public void AddInputSafetyGuard_KeyedValidator_StaysKeyedAndOutOfTheGuard()
    {
        var keyed = new CodeValidator("keyed");
        var services = new ServiceCollection();
        services.AddKeyedSingleton<IValidator<CreateOrderRequest>>("audit", keyed);
        services.AddInputSafetyGuard(typeof(GuardProbe).Assembly);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredKeyedService<IValidator<CreateOrderRequest>>("audit").ShouldBeSameAs(keyed);
        scope.ServiceProvider.GetRequiredService<IValidator<CreateOrderRequest>>()
            .Validate(new CreateOrderRequest { Reference = Script })
            .Errors.Select(e => e.ErrorCode).ShouldBe(["input.script-markup"]);
    }

    [Fact]
    public void AddInputSafetyGuard_MarkedTypeWithOwnValidator_LeavesOneScopedRegistration()
    {
        var services = new ServiceCollection();
        services.AddScoped<IValidator<CreateOrderRequest>, CreateOrderRequestValidator>();
        services.Count(d => d.ServiceType == typeof(IValidator<CreateOrderRequest>)).ShouldBe(1);

        services.AddInputSafetyGuard(typeof(GuardProbe).Assembly);

        var descriptor = services.Single(d => d.ServiceType == typeof(IValidator<CreateOrderRequest>));
        descriptor.Lifetime.ShouldBe(ServiceLifetime.Scoped);
        descriptor.ImplementationType.ShouldBeNull();
    }

    [Fact]
    public void AddInputSafetyGuard_OpenGenericMarkedType_IsSkipped()
    {
        var services = new ServiceCollection();
        services.AddInputSafetyGuard(typeof(GuardProbe).Assembly);

        services.ShouldNotContain(d => d.ServiceType.IsGenericType
                                       && d.ServiceType.GenericTypeArguments[0].IsGenericType
                                       && d.ServiceType.GenericTypeArguments[0].GetGenericTypeDefinition()
                                       == typeof(GenericRequest<>));
    }

    [Fact]
    public void AddInputSafetyGuard_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => ((IServiceCollection)null!).AddInputSafetyGuard());
        Should.Throw<ArgumentNullException>(() => new ServiceCollection().AddInputSafetyGuard(null!));
    }

    private static ListNode Chain(int nodes, string deepestNote)
    {
        var node = new ListNode { Note = deepestNote };
        for (var i = nodes - 1; i >= 1; i--)
            node = new ListNode { Note = "ok", Children = [node] };
        return node;
    }

    private sealed class CodeValidator : AbstractValidator<CreateOrderRequest>
    {
        public CodeValidator(string code) => RuleFor(x => x.Reference).Must(_ => false).WithErrorCode(code);
    }
}

[InputSafetyGuard]
public sealed class ListNode
{
    public string? Note { get; set; }

    public List<ListNode>? Children { get; set; }
}

[InputSafetyGuard]
public sealed class OddShapes
{
    public static string StaticNote { get; set; } = GuardProbe.Script;

    public KeyValuePair<string, string> Pair { get; set; }

    public string? Hidden { private get; set; }

    public string this[int index] => GuardProbe.Script;
}

public class BaseUser
{
    [InputSafetyExempt]
    public virtual string? Password { get; set; }
}

[InputSafetyGuard]
public sealed class DerivedUser : BaseUser
{
    public override string? Password { get; set; }
}

[InputSafetyGuard]
public sealed class GenericRequest<T>
{
    public T? Value { get; set; }
}
