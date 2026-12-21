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

### Guard every command by rule

One call can guard every command a rule selects, so a command nobody marked is still checked. This rule picks
every SlimBus command:

```csharp
builder.Services.AddValidatorsFromAssemblyContaining<Program>();
builder.Services.AddInputSafetyGuard(
    t => typeof(Fluents.Requests.INoResponse).IsAssignableFrom(t)
         || t.GetInterfaces().Any(i => i.IsGenericType
                                       && i.GetGenericTypeDefinition() == typeof(Fluents.Requests.IWitResponse<>)),
    new InputSafetyGuardOptions { CheckSqlPatterns = true }, // null uses the defaults: SQL check on
    typeof(Program).Assembly);                               // after AddValidatorsFrom…
```

- The call guards every concrete type the rule selects. It never guards interfaces, abstract types or open
  generic types.
- It also guards every marked type in the assemblies. A marked type keeps its attribute's settings.
- Each type is guarded once, whatever calls you make and however often.
- When 2 calls select the same unmarked type, the SQL check runs if either call turns it on.
- A validator registered between 2 guard calls joins the guard. Its failures come after the guard's.
- A validator registered after the last guard call replaces the guard. So call the guard after your own
  validators.
- Keyed validators are never touched.

To opt a selected command out, use one of 3 ways:

1. Leave the type out of the rule. It gets no guard.
2. Mark the type with `[InputSafetyGuard(CheckSqlPatterns = false)]`. Only the script check runs.
3. Mark a free-text property with `[InputSafetyExempt]`. That property is skipped.

A struct command can use ways 1 and 3 only. The guard attribute is for classes.
