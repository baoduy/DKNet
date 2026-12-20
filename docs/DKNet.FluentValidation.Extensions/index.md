# DKNet.FluentValidation.Extensions

FluentValidation rules and an opt-in request guard that refuse unsafe request text, for .NET developers building
APIs on DKNet.

[← All packages](../index.md#package-index)

## ✨ Why use it?

- Stop script markup and SQL-injection text at the API edge without writing the regexes yourself: seven field rules
  plug into `RuleFor(…)` like any FluentValidation rule.
- Protect a whole request type with one attribute. The guard checks every string in it, nested objects, lists,
  dictionaries and JSON values included, so a new field is covered the day it is added.
- Give clients a stable code to branch on (`input.script-markup`, `input.sql-pattern`, …) and a fixed message that
  never repeats the refused value back into logs or responses.
- Keep the request's own validator. Guard failures and the type's own rule failures come back together in one
  `ValidationResult`, and so in one DKNet 400 problem response.

## 🚀 Quick Start

Use a .NET 10 (or later) console project. The package brings FluentValidation; the example also builds a service
provider, so it adds `Microsoft.Extensions.DependencyInjection`.

```bash
dotnet new console -n QuickStart
cd QuickStart
dotnet add package DKNet.FluentValidation.Extensions
dotnet add package Microsoft.Extensions.DependencyInjection
```

Replace `Program.cs` with the example, then run `dotnet run`.

```csharp
using DKNet.FluentValidation.Extensions;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddValidatorsFromAssemblyContaining<CreateOrderRequestValidator>();
services.AddInputSafetyGuard(typeof(CreateOrderRequest).Assembly); // after AddValidatorsFrom…

using var provider = services.BuildServiceProvider();
using var scope = provider.CreateScope();
var validator = scope.ServiceProvider.GetRequiredService<IValidator<CreateOrderRequest>>();

var result = validator.Validate(new CreateOrderRequest
{
    CustomerName = "",
    Reference = "<script>alert(1)</script>",
    Items = [new OrderItem { Note = "first" }, new OrderItem { Note = "DROP TABLE Customers" }]
});

foreach (var failure in result.Errors)
    Console.WriteLine($"{failure.PropertyName}: {failure.ErrorCode} — {failure.ErrorMessage}");

[InputSafetyGuard]
public sealed class CreateOrderRequest
{
    public string? CustomerName { get; set; }
    public string? Reference { get; set; }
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
```

Output:

```text
Reference: input.script-markup — The value must not contain script markup.
Items[1].Note: input.sql-pattern — The value must not contain an SQL-injection pattern.
CustomerName: NotEmptyValidator — 'Customer Name' must not be empty.
```

The guard's two failures come first, then the failure from the type's own validator. In an ASP.NET Core API the same
result becomes a 400 problem response: see [Return refusals in the DKNet 400 response](return-refusals-as-400-problems.md).

## 🏗️ Architecture

![The host registers its validators, then AddInputSafetyGuard replaces the IValidator<T> of each marked type with InputSafetyGuardValidator<T>, which includes the host validators and walks the request with InputSafetyGuardWalker; the walker and the field rules both call InputSafetyDetectors, and the failures reach the DKNet 400 body through AddErrorResponses.](diagrams/components.svg)

Everything runs inside the consumer's process; the package holds no state between requests apart from a per-type
cache of the properties it walks. The guard is registered as a scoped `IValidator<T>`, one per marked type, and
creates the host's validators for that type inside the same scope. The field rules need no registration: they run
wherever the host's own validator runs. `AddErrorResponses` belongs to `DKNet.AspCore.Extensions` and is optional;
without it the failures reach whatever validation response the host already uses.

## 🔄 How it works

![Validate on a marked type runs PreValidate, which walks the request and checks each string for script markup, then SQL when switched on; a container nested past level 16 adds one input.too-deep failure and ends the walk; then the host validators run and one ValidationResult comes back with the guard failures first.](diagrams/guard-validation.svg)

The walk runs in FluentValidation's `PreValidate` step, before any rule, which is why its failures come first. The
SQL check is on unless the type is marked `[InputSafetyGuard(CheckSqlPatterns = false)]`. Each regex check has a
fixed 100 ms time limit; a check that runs out counts as a match, so slow input is refused, never let through. A null
request is not walked and is left to FluentValidation.

## 🧩 Features

- [Check single fields with input-safety rules](check-fields-with-rules.md) — seven `RuleFor(…)` rules, each with
  its own error code: script markup, SQL patterns, unsafe characters, identifiers, allowed values, country codes,
  phone numbers.
- [Guard every string in a marked request](guard-marked-requests.md) — mark a type with `[InputSafetyGuard]`,
  register the guard once, exempt a field, switch the SQL check off for one type, and the depth limit.
- [Return refusals in the DKNet 400 response](return-refusals-as-400-problems.md) — how each failure appears in the
  `errors` array of the problem body, and why no message repeats the refused value.

## 🔗 Related packages

- [DKNet.AspCore.Extensions](../DKNet.AspCore.Extensions/index.md) — reach for it to turn the validation result into
  the standard DKNet 400 problem body (`AddErrorResponses`) and to map the endpoints the requests arrive on.
