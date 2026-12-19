using Microsoft.Extensions.DependencyInjection;
using static FluentValidation.Extensions.Tests.Fixtures.GuardProbe;

namespace FluentValidation.Extensions.Tests.Guard;

/// <summary>
///     DRK-2708 §5 @unit guard scenarios. Paths follow brief R1 (gate DRK-2707 finding 1): FluentValidation's own
///     PropertyName convention — CLR member names, <c>.</c> between members, <c>[i]</c> per index — so the
///     spec's <c>address.street</c> reads <c>Address.Street</c> here.
/// </summary>
public class InputSafetyGuardTests
{
    // Scenario Outline: The guard checks every place a string can sit
    [Theory]
    [InlineData("the top-level reference field", "Reference")]
    [InlineData("the nested delivery address street", "Address.Street")]
    [InlineData("the second tag in the tag list", "Tags[1]")]
    [InlineData("the first line of the note array", "Lines[0]")]
    [InlineData("a key of the metadata dictionary", "Metadata[0].Key")]
    [InlineData("a value of the metadata dictionary", "Metadata[0].Value")]
    public void TheGuardChecksEveryPlaceAStringCanSit(string place, string path)
    {
        var order = place switch
        {
            "the top-level reference field" => new GuardedOrder { Reference = Script },
            "the nested delivery address street" => new GuardedOrder { Address = new DeliveryAddress { Street = Script } },
            "the second tag in the tag list" => new GuardedOrder { Tags = ["vip", Script] },
            "the first line of the note array" => new GuardedOrder { Lines = [Script, "second line"] },
            "a key of the metadata dictionary" => new GuardedOrder { Metadata = new() { [Script] = "ok" } },
            "a value of the metadata dictionary" => new GuardedOrder { Metadata = new() { ["source"] = Script } },
            _ => throw new ArgumentOutOfRangeException(nameof(place), place, null)
        };

        GuardProbe.Validate(order).ShouldHaveOutcome(Script, "input.script-markup", path);
    }

    // D11: null member, null element, empty list, value type — nothing to refuse.
    [Fact]
    public void Guard_NullMembersNullElementsAndEmptyLists_Pass()
    {
        var order = new GuardedOrder
        {
            Reference = null,
            Address = null,
            Tags = [null, "vip"],
            Lines = [],
            Metadata = [],
            Items = [null, new GuardedOrderItem { Note = null }],
            Quantity = 3
        };

        GuardProbe.Validate(order).ShouldHaveOutcome(null, null);
    }

    // Scenario Outline: The SQL check in the guard (DRK-2719: on by default, no setting needed)
    [Fact]
    public void TheSqlCheckInTheGuardIsOnByDefault_NoSetting_RefusedSqlPattern() =>
        GuardProbe.Validate(new GuardedOrder { Reference = "DROP TABLE Customers" })
            .ShouldHaveOutcome("DROP TABLE Customers", "input.sql-pattern", "Reference");

    [Fact]
    public void TheSqlCheckInTheGuardIsOffUnlessTurnedOn_On_RefusedSqlPattern() =>
        GuardProbe.Validate(new SqlGuardedOrder { Reference = "DROP TABLE Customers" })
            .ShouldHaveOutcome("DROP TABLE Customers", "input.sql-pattern", "Reference");

    // Scenario: The guard skips an exempt field
    [Fact]
    public void TheGuardSkipsAnExemptField() =>
        GuardProbe.Validate(new CreateUserRequest { UserName = "lan", Password = Script })
            .ShouldHaveOutcome(Script, null);

    // Presence sibling of the exempt scenario: the same request type IS guarded on a field not marked exempt.
    [Fact]
    public void Guard_SameRequestNonExemptField_IsChecked() =>
        GuardProbe.Validate(new CreateUserRequest { UserName = Script, Password = "secret" })
            .ShouldHaveOutcome(Script, "input.script-markup", "UserName");

    // Scenario Outline: The guard limits how deep a request can be nested (R2: the request is level 1)
    [Fact]
    public void TheGuardLimitsHowDeepARequestCanBeNested_16Levels_Accepted() =>
        GuardProbe.Validate(Nest(16, "ok")).ShouldHaveOutcome(null, null);

    [Fact]
    public void TheGuardLimitsHowDeepARequestCanBeNested_17Levels_RefusedTooDeep() =>
        // The 17th level holds script markup: nothing below the too-deep container is walked, so the ONE
        // failure is input.too-deep at that container's path (the 16th Child).
        GuardProbe.Validate(Nest(17, Script)).ShouldHaveOutcome(
            Script,
            "input.too-deep",
            "Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child");

    // R2: level 16 is "checked as normal".
    [Fact]
    public void Guard_ScriptAtLevel16_RefusedScriptMarkup() =>
        GuardProbe.Validate(Nest(16, Script)).ShouldHaveOutcome(
            Script,
            "input.script-markup",
            "Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Child.Note");

    // R6: an unmarked type keeps its own registration and is never walked.
    [Fact]
    public void AddInputSafetyGuard_UnmarkedTypeWithOwnValidator_RegistrationUnchanged()
    {
        var services = new ServiceCollection();
        services.AddScoped<IValidator<UnmarkedRequest>, UnmarkedRequestValidator>();
        services.AddInputSafetyGuard(typeof(GuardProbe).Assembly);

        var descriptor = services.Single(d => d.ServiceType == typeof(IValidator<UnmarkedRequest>));
        descriptor.ImplementationType.ShouldBe(typeof(UnmarkedRequestValidator));
        GuardProbe.Validate(new UnmarkedRequest { Note = Script }, s => s.AddScoped<IValidator<UnmarkedRequest>, UnmarkedRequestValidator>())
            .ShouldHaveOutcome(Script, null);
    }

    /// <summary>A chain of <paramref name="levels" /> orders; only the deepest one holds <paramref name="deepestNote" />.</summary>
    private static NestedOrder Nest(int levels, string deepestNote)
    {
        var node = new NestedOrder { Note = deepestNote };
        for (var level = levels - 1; level >= 1; level--)
            node = new NestedOrder { Note = "ok", Child = node };
        return node;
    }
}
