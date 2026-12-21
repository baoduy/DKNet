# Guard every string in a marked request

Part of [DKNet.FluentValidation.Extensions](index.md). Mark a request type with `[InputSafetyGuard]` and register the
guard once; every string in that type is then checked for script markup and SQL-injection patterns whenever its
`IValidator<T>` runs, whether or not the type has a validator of its own.

```csharp
using DKNet.FluentValidation.Extensions;
using FluentValidation;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddValidatorsFromAssemblyContaining<CreateOrderRequestValidator>();
builder.Services.AddInputSafetyGuard(typeof(CreateOrderRequest).Assembly); // after AddValidatorsFrom…

[InputSafetyGuard]
public sealed class CreateOrderRequest
{
    public string? CustomerName { get; set; }
    public string? Reference { get; set; }

    [InputSafetyExempt]                     // not checked, nor anything under it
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

[InputSafetyGuard(CheckSqlPatterns = false)] // script markup only
public sealed class ImportTicketRequest
{
    public string? Body { get; set; }
}
```

With this registration, an order whose `Reference` holds `<script>alert(1)</script>` is refused with
`input.script-markup` at `Reference`; `DROP TABLE Customers` in the second item's note is refused with
`input.sql-pattern` at `Items[1].Note`; `<script>` in `RichText` is accepted. An `ImportTicketRequest` whose `Body` is
`SELECT Name FROM dto.Accounts` is accepted, while `<script>x</script>` there is still refused with
`input.script-markup`. The [400 response page](return-refusals-as-400-problems.md) shows the full host and the
captured responses.

![AddValidatorsFrom… registers the host validators; AddInputSafetyGuard then finds the marked types, removes each one's IValidator<T> registrations and adds a scoped guard that wraps them; unmarked types are left alone, and a validator registered after the guard replaces it.](diagrams/guard-registration.svg)

`AddInputSafetyGuard` scans the assemblies you pass for classes carrying `[InputSafetyGuard]`. For each one it
removes the non-keyed `IValidator<T>` registrations already in the service collection and adds one scoped
`IValidator<T>`, the guard, which runs the walk and then those removed validators. Unmarked types are not touched.
What the walk does on each validation is drawn in the package's [How it works](index.md#-how-it-works).

### What the walk checks

- Every public, readable instance property with a public getter (indexers excluded), the nested objects, lists and
  arrays under it, dictionary keys and values, `Uri` values (as their original text), and `JsonNode`/`JsonElement`
  values, walked as JSON.
- `null`, numbers, dates, enums and other value types are skipped. An object shared by two members is walked
  once; an object that refers back to itself (a cycle) is followed until the depth limit below refuses it.
- Each string is checked for script markup, and for SQL-injection patterns unless the type sets
  `CheckSqlPatterns = false`. The checks are the same ones the [field rules](check-fields-with-rules.md)
  `NoScriptMarkup()` and `NoSqlInjectionPatterns()` run, with the same codes and messages.
- Failure paths follow FluentValidation's `PropertyName` convention: `Items[2].Note`, `Metadata[0].Key`,
  `Metadata[0].Value`. A dictionary entry is named by its position, never by its key text.

### The depth limit

The request object is level 1, and levels 1 to 16 are checked as normal. An object, list, dictionary or JSON
container at level 17 or deeper adds **one** `input.too-deep` failure ("The request is nested more than 16 levels
deep.") at that container's path and ends the walk: nothing below it, and no member after it, is checked. A
reference cycle therefore ends in one `input.too-deep` failure instead of an endless walk. Like the time limit, the
depth limit fails closed: a request that cannot be fully checked is refused.

## ⚙️ Configuration reference

| Setting | Type | Default | Effect |
|---|---|---|---|
| `[InputSafetyGuard]` | class attribute | — | Marks the type for the guard. |
| `InputSafetyGuardAttribute.CheckSqlPatterns` | `bool` | `true` | `false` checks script markup only. The default changed from `false` to `true` in 13.5.0. |
| `[InputSafetyExempt]` | property attribute | — | The walk skips this property and everything under it. |
| `AddInputSafetyGuard(params Assembly[] assemblies)` | `IServiceCollection` extension | — | Registers the guard for every marked type in `assemblies`. |

The depth limit (16) and the 100 ms time limit are fixed.

## 🧱 Where it fits

The guard is a FluentValidation `IValidator<T>`, so whatever runs validators for you runs it: an endpoint
validation filter or your own `ValidateAsync` call. In a DKNet API the endpoint filter that
`DKNet.AspCore.Extensions`' `AddErrorResponses` sets up turns its failures into the standard 400 body — see
[Return refusals in the DKNet 400 response](return-refusals-as-400-problems.md).

## ⚠️ Gotchas & limits

- **Register once, after every `AddValidatorsFrom…` call.** A validator for a marked type registered after
  `AddInputSafetyGuard` replaces the guard instead of joining it, and the walk silently stops running.
- **The mark is not inherited.** A class derived from a marked class is not guarded unless it carries
  `[InputSafetyGuard]` itself. Open generic types are skipped.
- **Lifetimes change.** The guard is scoped and builds the type's own validators from their registrations in that
  scope, so a validator registered as a singleton is created once per scope. Resolve the validator from a scope, not
  from the root provider.
- **SQL check on by default.** Ordinary sentences such as `Please select one from the list` are refused on a marked
  type. Switch the check off for that type, or exempt the free-text field.
- **Refuses, never cleans.** The guard does not strip or escape anything, and it does not replace parameterised
  queries or output encoding.
- **Strings only.** Values held as other types (for example a `byte[]` or a number) are not inspected.
