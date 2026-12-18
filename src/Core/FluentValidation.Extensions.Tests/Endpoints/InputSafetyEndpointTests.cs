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
}
