using System.Net.Http.Json;
using System.Text.Json;
using DKNet.AspCore.Extensions.Responses;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SharpGrip.FluentValidation.AutoValidation.Endpoints.Extensions;

namespace FluentValidation.Extensions.Tests.Fixtures;

/// <summary>One error item of the DKNet 400 body (<c>errors[]</c>).</summary>
public sealed record ErrorEntry(string? Field, string? Code, string? Message);

/// <summary>
///     A real minimal-API host: the host's validators, then the DKNet error responses, then the guard
///     (R5 order), with endpoint auto-validation on every route. Every @integration scenario runs here, the
///     two @existing ones included, so they prove nothing changes where the guard IS registered.
/// </summary>
public sealed class InputSafetyTestHost : IAsyncDisposable
{
    private WebApplication _app = null!;

    public HttpClient Client { get; private set; } = null!;

    public static async Task<InputSafetyTestHost> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddValidatorsFromAssemblyContaining<InputSafetyTestHost>();
        builder.Services.AddErrorResponses();
        builder.Services.AddInputSafetyGuard(typeof(InputSafetyTestHost).Assembly);

        var app = builder.Build();
        var api = app.MapGroup("/api").AddFluentValidationAutoValidation();
        api.MapPost("/customers/checked", (CheckedCustomerRequest _) => TypedResults.Created("/api/customers/1"));
        api.MapPost("/customers", (CreateCustomerRequest _) => TypedResults.Created("/api/customers/1"));
        api.MapPost("/orders", (CreateOrderRequest _) => TypedResults.Created("/api/orders/1"));
        api.MapPost("/orders/unvalidated", (UnvalidatedOrderRequest _) => TypedResults.Created("/api/orders/1"));
        api.MapPost("/tickets/import", (ImportTicketRequest _) => TypedResults.Created("/api/tickets/1"));
        api.MapPost("/customers/lookup", (LookupCustomerRequest _) => TypedResults.Ok());

        await app.StartAsync();
        return new InputSafetyTestHost { _app = app, Client = app.GetTestClient() };
    }

    public static async Task<IReadOnlyList<ErrorEntry>> ReadErrorsAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("errors").EnumerateArray()
            .Select(e => new ErrorEntry(
                e.TryGetProperty("field", out var f) ? f.GetString() : null,
                e.TryGetProperty("code", out var c) ? c.GetString() : null,
                e.TryGetProperty("message", out var m) ? m.GetString() : null))
            .ToList();
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
