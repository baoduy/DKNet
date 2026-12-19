using System.Net;
using System.Net.Http.Json;
using static FluentValidation.Extensions.Tests.Fixtures.GuardProbe;

namespace FluentValidation.Extensions.Tests.Endpoints;

/// <summary>
///     DRK-2708 §5 @integration scenarios, through a real host that registers the DKNet error responses and the
///     guard (<see cref="InputSafetyTestHost" />). Field paths follow brief R1: FluentValidation's PropertyName
///     convention, so the spec's <c>items[2].note</c> reads <c>Items[2].Note</c>.
/// </summary>
public class InputSafetyEndpointTests
{
    [Fact]
    public async Task ACustomerNoteWithAScriptTagIsRefusedWithACode()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync(
            "/api/customers/checked", new CheckedCustomerRequest { Name = "Lan", Note = Script });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await InputSafetyTestHost.ReadErrorsAsync(response)).ShouldHaveSingleItem();
        error.Code.ShouldBe("input.script-markup");
        error.Field.ShouldBe("Note");
    }

    [Fact]
    public async Task ACustomerNoteWithPlainTextIsAccepted()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync(
            "/api/customers/checked", new CheckedCustomerRequest { Name = "Lan", Note = "O'Brien" });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task TheRefusalMessageDoesNotRepeatTheRejectedValue()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync(
            "/api/customers/checked", new CheckedCustomerRequest { Name = "Lan", Note = Script });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = await InputSafetyTestHost.ReadErrorsAsync(response);
        errors.ShouldNotBeEmpty();
        errors.ShouldAllBe(e => e.Message != null && !e.Message.Contains(Script));
    }

    [Fact]
    public async Task TheGuardRefusesScriptMarkupDeepInsideAMarkedOrder()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync("/api/orders", new CreateOrderRequest
        {
            CustomerName = "Lan",
            Items = [new() { Note = "first" }, new() { Note = "second" }, new() { Note = Script }]
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await InputSafetyTestHost.ReadErrorsAsync(response)).ShouldHaveSingleItem();
        error.Code.ShouldBe("input.script-markup");
        error.Field.ShouldBe("Items[2].Note");
    }

    [Fact]
    public async Task TheGuardChecksAMarkedRequestThatHasNoValidatorOfItsOwn()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync(
            "/api/orders/unvalidated", new UnvalidatedOrderRequest { Reference = Script });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await InputSafetyTestHost.ReadErrorsAsync(response)).ShouldHaveSingleItem();
        error.Code.ShouldBe("input.script-markup");
        error.Field.ShouldBe("Reference");
    }

    [Fact]
    public async Task GuardErrorsAndTheRequestsOwnValidatorErrorsComeBackTogether()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync(
            "/api/orders", new CreateOrderRequest { CustomerName = null, Reference = Script });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = await InputSafetyTestHost.ReadErrorsAsync(response);
        errors.Count.ShouldBe(2);
        errors.ShouldContain(e => e.Field == "CustomerName" && e.Code == "order.customer-name-required");
        errors.ShouldContain(e => e.Field == "Reference" && e.Code == "input.script-markup");
    }

    // @existing
    [Fact]
    public async Task ARequestThatIsNotOptedInBehavesAsBefore()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync(
            "/api/customers", new CreateCustomerRequest { Name = "Lan", Note = Script });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    // @existing
    [Fact]
    public async Task AnExistingValidationFailureKeepsTodaysResponse()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync(
            "/api/customers", new CreateCustomerRequest { Name = null, Note = "hello" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await InputSafetyTestHost.ReadErrorsAsync(response)).ShouldHaveSingleItem();
        error.Code.ShouldBe("customer.name-required");
        error.Field.ShouldBe("Name");
    }

    // ---- DRK-2719 §5: wider SQL-statement check, on by default, in the request guard ----

    private const string SqlStatement = "SELECT Name FROM dto.Accounts";

    // @new
    [Fact]
    public async Task AMarkedOrderRequestWithNoSettingRefusesSqlStatementText() =>
        await ShouldBeRefusedAsync(
            await PostOrderAsync(new CreateOrderRequest { CustomerName = "Lan", Reference = "SELECT * FROM dto.Accounts" }),
            "input.sql-pattern",
            "Reference");

    // @new — "second line item" = Items[1]
    [Fact]
    public async Task TheDefaultCheckReachesNestedTextFields() =>
        await ShouldBeRefusedAsync(
            await PostOrderAsync(new CreateOrderRequest
            {
                CustomerName = "Lan",
                Items = [new() { Note = "first" }, new() { Note = "DROP TABLE Customers" }]
            }),
            "input.sql-pattern",
            "Items[1].Note");

    // @existing
    [Fact]
    public async Task ARequestTypeWithTheSqlCheckOffStillAcceptsSqlStatementText()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync(
            "/api/tickets/import", new ImportTicketRequest { Body = SqlStatement });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    // @existing
    [Fact]
    public async Task TheScriptMarkupCheckStillRunsWhenTheSqlCheckIsOff()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync(
            "/api/tickets/import", new ImportTicketRequest { Body = "<script>alert(1)</script>" });

        await ShouldBeRefusedAsync(response, "input.script-markup", "Body");
    }

    // @new — Scenario Outline: The guard refuses the new SQL statements
    [Theory]
    [InlineData("SELECT Name FROM dto.Accounts")]
    [InlineData("select id, name from users")]
    [InlineData("Please select one from the list")]
    [InlineData("UPDATE dto.Accounts SET Balance = 0")]
    [InlineData("Update profile set to private")]
    [InlineData("ALTER TABLE Accounts ADD Note int")]
    [InlineData("CREATE TABLE T (Id int)")]
    [InlineData("MERGE INTO Accounts")]
    [InlineData("EXEC sp_who")]
    [InlineData("execute xp_cmdshell 'dir'")]
    [InlineData("EXEC dbo.DoWork")]
    [InlineData("EXECUTE dbo.DoWork")]
    public async Task TheGuardRefusesTheNewSqlStatements(string text) =>
        await ShouldBeRefusedAsync(
            await PostOrderAsync(new CreateOrderRequest { CustomerName = "Lan", Reference = text }),
            "input.sql-pattern",
            "Reference");

    // @existing — Scenario Outline: The guard lets ordinary text pass
    [Theory]
    [InlineData("select")]
    [InlineData("Please update my address")]
    [InlineData("Exec team meeting")]
    [InlineData("Execute the plan")]
    [InlineData("Selected items from stock")]
    [InlineData("Executive summary")]
    public async Task TheGuardLetsOrdinaryTextPass(string text) =>
        (await PostOrderAsync(new CreateOrderRequest { CustomerName = "Lan", Reference = text }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

    // @existing — "a note of two lines" = Note with "\n"
    [Fact]
    public async Task SelectAndFromOnDifferentLinesPass() =>
        (await PostOrderAsync(new CreateOrderRequest { CustomerName = "Lan", Note = "Please select a country.\nFrom: Lan" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

    // @new
    [Fact]
    public async Task SelectStarAndFromOnDifferentLinesAreStillRefusedAsToday() =>
        await ShouldBeRefusedAsync(
            await PostOrderAsync(new CreateOrderRequest { CustomerName = "Lan", Note = "SELECT *\nFROM Accounts" }),
            "input.sql-pattern",
            "Note");

    // @new — Scenario Outline: The guard still refuses today's SQL patterns
    [Theory]
    [InlineData("1 UNION ALL SELECT password")]
    [InlineData("1 UNION SELECT name")]
    [InlineData("DROP DATABASE Sales")]
    [InlineData("TRUNCATE TABLE Orders")]
    [InlineData("DELETE FROM Orders")]
    [InlineData("INSERT INTO Orders VALUES(1)")]
    [InlineData("' OR '1'='1")]
    [InlineData("x'; --")]
    [InlineData("x' --")]
    public async Task TheGuardStillRefusesTodaysSqlPatterns(string text) =>
        await ShouldBeRefusedAsync(
            await PostOrderAsync(new CreateOrderRequest { CustomerName = "Lan", Reference = text }),
            "input.sql-pattern",
            "Reference");

    // @new
    [Fact]
    public async Task TheRefusalMessageNeverRepeatsTheRefusedValue()
    {
        var error = await ShouldBeRefusedAsync(
            await PostOrderAsync(new CreateOrderRequest { CustomerName = "Lan", Reference = "UPDATE dto.Accounts SET Balance = 0" }),
            "input.sql-pattern",
            "Reference");

        error.Message.ShouldBe("The value must not contain an SQL-injection pattern.");
        error.Message!.ShouldNotContain("dto.Accounts");
    }

    // @existing
    [Fact]
    public async Task AnExemptFieldIsStillSkippedByTheDefaultCheck() =>
        (await PostOrderAsync(new CreateOrderRequest { CustomerName = "Lan", RichText = SqlStatement }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

    // @existing
    [Fact]
    public async Task ARequestTypeWithoutTheGuardIsNotChecked()
    {
        await using var host = await InputSafetyTestHost.StartAsync();

        var response = await host.Client.PostAsJsonAsync(
            "/api/customers/lookup", new LookupCustomerRequest { Name = SqlStatement });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // "treasury-ops sends the order": one POST to /api/orders on a fresh host.
    private static async Task<HttpResponseMessage> PostOrderAsync(CreateOrderRequest order)
    {
        await using var host = await InputSafetyTestHost.StartAsync();
        var response = await host.Client.PostAsJsonAsync("/api/orders", order);
        await response.Content.LoadIntoBufferAsync();
        return response;
    }

    // "the request is refused with code …": 400 with exactly one error, that code, on that field path.
    private static async Task<ErrorEntry> ShouldBeRefusedAsync(HttpResponseMessage response, string code, string field)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await InputSafetyTestHost.ReadErrorsAsync(response)).ShouldHaveSingleItem();
        error.Code.ShouldBe(code);
        error.Field.ShouldBe(field);
        return error;
    }
}
