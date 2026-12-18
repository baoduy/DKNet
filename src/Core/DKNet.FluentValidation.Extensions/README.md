# DKNet.FluentValidation.Extensions

Input-safety rules for FluentValidation and an opt-in request guard. A failure carries a stable error code
(`input.script-markup`, `input.sql-pattern`, …) and never repeats the rejected value.

## Rules

```csharp
RuleFor(x => x.Note).NoScriptMarkup();           // input.script-markup
RuleFor(x => x.Search).NoSqlInjectionPatterns(); // input.sql-pattern (opt-in: "delete from my cart" is refused)
RuleFor(x => x.Name).NoUnsafeCharacters();       // input.unsafe-characters
RuleFor(x => x.UserName).ValidIdentifier();      // input.invalid-identifier
RuleFor(x => x.SortBy).OneOf(["name", "createdOn"]); // input.value-not-allowed (ignores case)
RuleFor(x => x.Country).IsoCountryCode();        // input.invalid-country-code
RuleFor(x => x.Phone).E164Phone();               // input.invalid-phone
```

Every rule lets an empty or missing value pass; use `NotEmpty()` for required fields. Each regex check has a fixed
100 ms time limit and refuses the value when it runs out.

## Request guard

```csharp
[InputSafetyGuard(CheckSqlPatterns = false)]
public sealed class CreateOrderRequest
{
    public string? Reference { get; set; }

    [InputSafetyExempt]
    public string? RichText { get; set; }
}

builder.Services.AddValidatorsFromAssemblyContaining<Program>();
builder.Services.AddInputSafetyGuard(typeof(Program).Assembly); // after AddValidatorsFrom…
```

The guard checks every string in a marked type (nested objects, lists, arrays, dictionary keys and values) for
script markup, and for SQL-injection patterns when `CheckSqlPatterns` is on. Failures use FluentValidation's
`PropertyName` paths (`Items[2].Note`, `Metadata[0].Key`) and come back together with the type's own validator
failures. A request nested more than 16 levels deep is refused with `input.too-deep`.
