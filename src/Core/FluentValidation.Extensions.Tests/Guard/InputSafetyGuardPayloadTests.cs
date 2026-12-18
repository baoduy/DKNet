using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using static FluentValidation.Extensions.Tests.Fixtures.GuardProbe;

namespace FluentValidation.Extensions.Tests.Guard;

/// <summary>
///     DRK-2712 REWORK round 1: the guard on payload shapes System.Text.Json binds (JsonNode, JsonElement, Uri),
///     on shared references and fan-out cycles, on a null model, and the R5 registration-order limit.
/// </summary>
public class InputSafetyGuardPayloadTests
{
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(1);

    // B1: a JsonNode member is walked as JSON, never through Parent/Root.
    [Fact]
    public void Guard_JsonNodeArray_IsValidAndQuick()
    {
        var request = Bind("""{"data":[1,2,3,4,5,6]}""");

        var watch = Stopwatch.StartNew();
        var result = Validate(request);
        watch.Stop();

        result.ShouldHaveOutcome(null, null);
        watch.Elapsed.ShouldBeLessThan(Quick);
    }

    [Theory]
    [InlineData("""{"data":{"k":"<script>alert(1)</script>"}}""", "Data[0].Value")]
    [InlineData("""{"data":"<script>alert(1)</script>"}""", "Data")]
    [InlineData("""{"data":{"<script>alert(1)</script>":1}}""", "Data[0].Key")]
    [InlineData("""{"data":[{"a":1},{"b":"<script>alert(1)</script>"}]}""", "Data[1][0].Value")]
    [InlineData("""{"data":{"a":"ok","b":"<script>alert(1)</script>"}}""", "Data[1].Value")]
    public void Guard_JsonNodeString_RefusedAtItsJsonPath(string json, string path) =>
        Validate(Bind(json)).ShouldHaveOutcome(Script, "input.script-markup", path);

    // R2 on JSON: Data is level 2, so 15 nested arrays inside it reach level 16, 16 reach level 17.
    [Fact]
    public void Guard_JsonNodeNested16Levels_Accepted() =>
        Validate(Bind($$"""{"data":{{Arrays(15)}}}""")).ShouldHaveOutcome(null, null);

    [Fact]
    public void Guard_JsonNodeNested17Levels_RefusedTooDeep() =>
        Validate(Bind($$"""{"data":{{Arrays(16)}}}""")).ShouldHaveOutcome(
            null,
            "input.too-deep",
            "Data" + string.Concat(Enumerable.Repeat("[0]", 15)));

    // R2: the first too-deep ends the walk; a later member is not checked.
    [Fact]
    public void Guard_TooDeepThenScriptInALaterMember_OnlyTooDeep() =>
        Validate(Bind($$"""{"data":{{Arrays(16)}},"callback":"javascript:alert(1)"}""")).ShouldHaveOutcome(
            "javascript:alert(1)",
            "input.too-deep",
            "Data" + string.Concat(Enumerable.Repeat("[0]", 15)));

    // I1: a Uri is a string leaf; its getters are never called.
    [Fact]
    public void Guard_RelativeUri_IsValid() =>
        Validate(Bind("""{"callback":"/orders/1"}""")).ShouldHaveOutcome(null, null);

    [Fact]
    public void Guard_ScriptUri_RefusedAtCallback() =>
        Validate(Bind("""{"callback":"javascript:alert(1)"}"""))
            .ShouldHaveOutcome("javascript:alert(1)", "input.script-markup", "Callback");

    // I2: strings bound as JsonElement (object members, Dictionary<string, object> values) are checked.
    [Theory]
    [InlineData("""{"bag":{"k":"<script>alert(1)</script>"}}""", "Bag[0].Value")]
    [InlineData("""{"extra":"<script>alert(1)</script>"}""", "Extra")]
    [InlineData("""{"extra":{"k":["ok","<script>alert(1)</script>"]}}""", "Extra[0].Value[1]")]
    [InlineData("""{"extra":{"<script>alert(1)</script>":true}}""", "Extra[0].Key")]
    [InlineData("""{"extra":{"a":1,"b":"<script>alert(1)</script>"}}""", "Extra[1].Value")]
    public void Guard_JsonElementString_RefusedAtItsPath(string json, string path) =>
        Validate(Bind(json)).ShouldHaveOutcome(Script, "input.script-markup", path);

    [Fact]
    public void Guard_JsonElementNonStrings_AreValid() =>
        Validate(Bind("""{"extra":[1,true,null,{"n":2.5}],"bag":{"k":1}}""")).ShouldHaveOutcome(null, null);

    [Fact]
    public void Guard_JsonElementNested17Levels_RefusedTooDeep() =>
        Validate(Bind($$"""{"extra":{{Arrays(16)}}}""")).ShouldHaveOutcome(
            null,
            "input.too-deep",
            "Extra" + string.Concat(Enumerable.Repeat("[0]", 15)));

    // R2 on JSON objects: each nested object is a level, for JsonNode and JsonElement alike.
    [Theory]
    [InlineData("data", "Data")]
    [InlineData("extra", "Extra")]
    public void Guard_JsonObjectsNested17Levels_RefusedTooDeep(string member, string path) =>
        Validate(Bind($$"""{"{{member}}":{{Objects(16)}}}""")).ShouldHaveOutcome(
            null,
            "input.too-deep",
            path + string.Concat(Enumerable.Repeat("[0].Value", 15)));

    [Theory]
    [InlineData("data")]
    [InlineData("extra")]
    public void Guard_JsonObjectsNested16Levels_Accepted(string member) =>
        Validate(Bind($$"""{"{{member}}":{{Objects(15)}}}""")).ShouldHaveOutcome(null, null);

    [Fact]
    public void Guard_JsonStrings_GetTheSqlCheckWhenItIsOn()
    {
        var request = new SqlJsonRequest
        {
            Data = JsonNode.Parse("""["DROP TABLE Customers"]"""),
            Extra = JsonDocument.Parse("\"DROP TABLE Customers\"").RootElement
        };

        Validate(request).Errors.Select(e => (e.PropertyName, e.ErrorCode)).ShouldBe(
        [
            ("Data[0]", "input.sql-pattern"),
            ("Extra", "input.sql-pattern")
        ]);
    }

    // Total walk bounded by payload size: a shared reference is walked once.
    [Fact]
    public void Guard_SharedReference_WalkedOnceAtItsFirstPath()
    {
        var shared = new Fork { Note = Script };

        Validate(new Fork { Left = shared, Right = shared })
            .ShouldHaveOutcome(Script, "input.script-markup", "Left.Note");
    }

    [Fact]
    public void Guard_SharedReferenceFanOut_IsValidAndQuick()
    {
        // 8 nodes, each listing the next node 10 times: 10^7 paths, 8 distinct objects.
        var node = new ListNode { Note = "ok" };
        for (var i = 1; i < 8; i++)
            node = new ListNode { Note = "ok", Children = Enumerable.Repeat(node, 10).ToList() };

        var watch = Stopwatch.StartNew();
        var result = Validate(node);
        watch.Stop();

        result.ShouldHaveOutcome(null, null);
        watch.Elapsed.ShouldBeLessThan(Quick);
    }

    // R2: a cycle with fan-out still ends in ONE too-deep failure, quickly.
    [Fact]
    public void Guard_FanOutCycle_OneTooDeepAndQuick()
    {
        var fork = new Fork { Note = "ok" };
        fork.Left = fork;
        fork.Right = fork;

        var watch = Stopwatch.StartNew();
        var result = Validate(fork);
        watch.Stop();

        result.ShouldHaveOutcome(
            null,
            "input.too-deep",
            "Left.Left.Left.Left.Left.Left.Left.Left.Left.Left.Left.Left.Left.Left.Left.Left");
        watch.Elapsed.ShouldBeLessThan(Quick);
    }

    // N1: a null model throws what FluentValidation throws without the guard.
    [Fact]
    public void Guard_NullModel_ThrowsLikeFluentValidation()
    {
        var expected = Should.Throw<Exception>(() => new InlineValidator<Fork>().Validate((Fork)null!));

        var actual = Should.Throw<Exception>(() => Validate<Fork>(null!));

        actual.GetType().ShouldBe(expected.GetType());
        actual.Message.ShouldBe(expected.Message);
    }

    // N2 (R5, brief Q1 default): a validator registered AFTER AddInputSafetyGuard replaces the guard.
    [Fact]
    public void AddInputSafetyGuard_ValidatorRegisteredAfterIt_ReplacesTheGuard()
    {
        var services = new ServiceCollection();
        services.AddInputSafetyGuard(typeof(GuardProbe).Assembly);
        services.AddScoped<IValidator<CreateOrderRequest>, CreateOrderRequestValidator>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var validator = scope.ServiceProvider.GetRequiredService<IValidator<CreateOrderRequest>>();

        validator.ShouldBeOfType<CreateOrderRequestValidator>();
        validator.Validate(new CreateOrderRequest { CustomerName = "Lan", Reference = Script }).Errors.ShouldBeEmpty();
    }

    private static JsonPayloadRequest Bind(string json) =>
        JsonSerializer.Deserialize<JsonPayloadRequest>(json, JsonSerializerOptions.Web)!;

    private static string Arrays(int count) => new string('[', count) + new string(']', count);

    private static string Objects(int count) =>
        string.Concat(Enumerable.Repeat("""{"a":""", count)) + "1" + new string('}', count);
}

[InputSafetyGuard]
public sealed class JsonPayloadRequest
{
    public JsonNode? Data { get; set; }

    public Uri? Callback { get; set; }

    public Dictionary<string, object>? Bag { get; set; }

    public object? Extra { get; set; }
}

[InputSafetyGuard(CheckSqlPatterns = true)]
public sealed class SqlJsonRequest
{
    public JsonNode? Data { get; set; }

    public object? Extra { get; set; }
}

[InputSafetyGuard]
public sealed class Fork
{
    public string? Note { get; set; }

    public Fork? Left { get; set; }

    public Fork? Right { get; set; }
}
