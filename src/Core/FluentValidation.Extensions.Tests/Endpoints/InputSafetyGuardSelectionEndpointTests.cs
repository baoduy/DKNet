using System.Net;
using System.Net.Http.Json;
using DKNet.AspCore.Extensions.Responses;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using SharpGrip.FluentValidation.AutoValidation.Endpoints.Extensions;

namespace FluentValidation.Extensions.Tests.Endpoints;

/// <summary>
///     DRK-2757 §5 @integration scenario, through its own minimal-API host that registers the guard with the rule
///     "every SlimBus command" (brief §7 slice note 1: <see cref="InputSafetyTestHost" /> keeps the existing call).
/// </summary>
public class InputSafetyGuardSelectionEndpointTests
{
    [Fact]
    public async Task AnUnmarkedCommandTheRuleSelectsIsRefusedAtItsEndpoint()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddErrorResponses();
        builder.Services.AddInputSafetyGuard(SelectionRules.EverySlimBusCommand, null, typeof(CreateTransfer).Assembly);
        await using var app = builder.Build();
        app.MapGroup("/api").AddFluentValidationAutoValidation()
            .MapPost("/transfers", (CreateTransfer _) => TypedResults.Created("/api/transfers/1"));
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var client = app.GetTestClient();

        var response = await client.PostAsJsonAsync(
            "/api/transfers", new CreateTransfer("DROP TABLE Customers", 100.00m), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var error = (await InputSafetyTestHost.ReadErrorsAsync(response)).ShouldHaveSingleItem();
        error.Code.ShouldBe("input.sql-pattern");
        error.Field.ShouldBe("Note");
    }
}
