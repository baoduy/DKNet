# Return refusals in the DKNet 400 response

Part of [DKNet.FluentValidation.Extensions](index.md). A refused field or request is an ordinary FluentValidation
failure, so in a DKNet API it reaches the client through the same 400 problem response as any other validation
failure. Register `AddErrorResponses` from [DKNet.AspCore.Extensions](../DKNet.AspCore.Extensions/shape-error-responses.md)
and attach the validation filter to the routes:

```bash
dotnet new web -n WebGuard
cd WebGuard
dotnet add package DKNet.AspCore.Extensions
dotnet add package DKNet.FluentValidation.Extensions
```

```csharp
using DKNet.AspCore.Extensions.Responses;
using DKNet.FluentValidation.Extensions;
using FluentValidation;
using SharpGrip.FluentValidation.AutoValidation.Endpoints.Extensions;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddValidatorsFromAssemblyContaining<CreateOrderRequestValidator>();
builder.Services.AddErrorResponses();
builder.Services.AddInputSafetyGuard(typeof(CreateOrderRequest).Assembly); // after AddValidatorsFrom…

var app = builder.Build();
var api = app.MapGroup("/api").AddFluentValidationAutoValidation();
api.MapPost("/orders", (CreateOrderRequest _) => TypedResults.Created("/api/orders/1"));
api.MapPost("/tickets", (ImportTicketRequest _) => TypedResults.Created("/api/tickets/1"));
await app.RunAsync();

[InputSafetyGuard]
public sealed class CreateOrderRequest
{
    public string? CustomerName { get; set; }
    public string? Reference { get; set; }

    [InputSafetyExempt]
    public string? RichText { get; set; }

    public List<OrderItem> Items { get; set; } = [];
}

public sealed class OrderItem
{
    public string? Note { get; set; }
}

public sealed class CreateOrderRequestValidator : AbstractValidator<CreateOrderRequest>
{
    public CreateOrderRequestValidator() => RuleFor(x => x.CustomerName).NotEmpty();
}

[InputSafetyGuard(CheckSqlPatterns = false)]
public sealed class ImportTicketRequest
{
    public string? Body { get; set; }
}
```

Posting this body to `/api/orders`:

```json
{"customerName":"","reference":"<script>alert(1)</script>","richText":"<script>ok</script>","items":[{"note":"first"},{"note":"DROP TABLE Customers"}]}
```

returns `400 Bad Request` with `Content-Type: application/problem+json` and this body (formatted for reading):

```json
{
  "type": "BadRequest",
  "title": "Error",
  "status": 400,
  "errors": [
    { "message": "The value must not contain script markup.", "code": "input.script-markup", "field": "Reference" },
    { "message": "The value must not contain an SQL-injection pattern.", "code": "input.sql-pattern", "field": "Items[1].Note" },
    { "message": "'Customer Name' must not be empty.", "code": "NotEmptyValidator", "field": "CustomerName" }
  ],
  "traceId": "00-8759942b9ae5bbeda23777cfa54787f5-4615f238dd52e0ef-02"
}
```

`RichText` is exempt, so its `<script>` adds nothing. In the same run, `{"customerName":"Lan","richText":"<script>ok</script>"}`
returned `201 Created`; posting `{"body":"SELECT Name FROM dto.Accounts"}` to `/api/tickets` returned `201 Created`,
and `{"body":"<script>x</script>"}` there returned 400 with one `input.script-markup` error at `Body`.

![The client posts a JSON body; the validation filter calls the guard validator, gets the ValidationResult back and, when it is invalid, hands it to the DKNet 400 factory, which answers 400 problem+json with an errors array; a valid request goes on to the endpoint handler and answers 201.](diagrams/refusal-response.svg)

Each failure becomes one `errors` item: `field` is the failure's `PropertyName` (the guard's path, such as
`Items[1].Note`), `code` is its `ErrorCode` (an `input.*` code, see the [rules table](check-fields-with-rules.md)),
and `message` is its fixed message. The guard's failures come first, then those of the type's own validator. The
diagram does not show the `StatusCode` and `Customize` callbacks of `ErrorResponseOptions`: they run for these
failures exactly as for any other validation failure.

### No message repeats the refused value

Every `input.*` message is a fixed sentence chosen by its code, and a dictionary entry's path names its position
(`Metadata[0].Key`), never its key text. Nothing the client sent is copied into the response, so a refused script or
SQL fragment is not reflected back to the client, or into logs that record the response.

## 🧱 Where it fits

| Piece | Package | Role |
|---|---|---|
| `[InputSafetyGuard]`, field rules, `AddInputSafetyGuard` | DKNet.FluentValidation.Extensions | Produce the failures. |
| `AddErrorResponses` | [DKNet.AspCore.Extensions](../DKNet.AspCore.Extensions/shape-error-responses.md) | Registers the endpoint auto-validation factory that writes the 400 body. |
| `AddFluentValidationAutoValidation()` on the route group | SharpGrip.FluentValidation.AutoValidation.Endpoints (brought by DKNet.AspCore.Extensions) | Runs `IValidator<T>` for the bound request before the handler. |

## ⚠️ Gotchas & limits

- **The filter must be on the route.** `AddErrorResponses` does not add validation to every endpoint; without
  `AddFluentValidationAutoValidation()` on the route or group, nothing validates the request and the guard never
  runs.
- **Only requests that are validated are refused.** A marked type bound by an endpoint without validation, or read
  by hand from the body, is not checked.
- **Your own messages are your responsibility.** The no-echo rule covers the `input.*` failures. A custom message on
  one of your own rules (for example one using `{PropertyValue}`) can still repeat the value.
