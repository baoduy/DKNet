# Check single fields with input-safety rules

Part of [DKNet.FluentValidation.Extensions](index.md). Seven rule extensions on FluentValidation's `IRuleBuilder` for
`string?` members. Use them in the request's own validator, field by field, when you want a check on some fields only;
use the [request guard](guard-marked-requests.md) when every string in a type should be checked.

```csharp
using DKNet.FluentValidation.Extensions;
using FluentValidation;

var result = new SignUpRequestValidator().Validate(new SignUpRequest
{
    Note = "<img src=x onerror=alert(1)>",
    Search = "' OR 1=1 --",
    Name = "Lan‮",
    UserName = "lan nguyen",
    SortBy = "price",
    Country = "vn",
    Phone = "0912345678"
});

foreach (var failure in result.Errors)
    Console.WriteLine($"{failure.PropertyName}: {failure.ErrorCode} — {failure.ErrorMessage}");

public sealed class SignUpRequest
{
    public string? Note { get; set; }
    public string? Search { get; set; }
    public string? Name { get; set; }
    public string? UserName { get; set; }
    public string? SortBy { get; set; }
    public string? Country { get; set; }
    public string? Phone { get; set; }
}

public sealed class SignUpRequestValidator : AbstractValidator<SignUpRequest>
{
    public SignUpRequestValidator()
    {
        RuleFor(x => x.Note).NoScriptMarkup();
        RuleFor(x => x.Search).NoSqlInjectionPatterns();
        RuleFor(x => x.Name).NoUnsafeCharacters();
        RuleFor(x => x.UserName).ValidIdentifier();
        RuleFor(x => x.SortBy).OneOf(["name", "createdOn"]);
        RuleFor(x => x.Country).IsoCountryCode();
        RuleFor(x => x.Phone).E164Phone();
    }
}
```

Output:

```text
Note: input.script-markup — The value must not contain script markup.
Search: input.sql-pattern — The value must not contain an SQL-injection pattern.
Name: input.unsafe-characters — The value must not contain control, zero-width or bidi-override characters.
UserName: input.invalid-identifier — The value may contain only ASCII letters, digits, '_', '.' and '-'.
SortBy: input.value-not-allowed — The value is not one of the allowed values.
Country: input.invalid-country-code — The value must be an uppercase ISO 3166-1 alpha-2 country code.
Phone: input.invalid-phone — The value must be an E.164 phone number: '+' and 2 to 15 digits, not starting with 0.
```

![A field rule lets an empty or null value pass; otherwise InputSafetyDetectors checks the value, and a refused value, or a regex check that runs past 100 ms, adds a failure with the rule's input code and fixed message.](diagrams/field-rules.svg)

Every rule lets an empty or `null` value pass, so add `NotEmpty()` when the field is required. A refused value adds
one failure with the rule's error code (the constants on `InputSafetyErrorCodes`) and a fixed message. The diagram
does not show which check each rule runs; the table below does.

| Rule | Error code | Refuses |
|---|---|---|
| `NoScriptMarkup()` | `input.script-markup` | `<script`, `</script`, `<iframe`, `<object`, `<embed`, `javascript:` (also with tab, CR or LF inside the word), and any tag carrying an `on…=` event attribute. Case is ignored. |
| `NoSqlInjectionPatterns()` | `input.sql-pattern` | Keyword pairs: `UNION [ALL] SELECT`, `SELECT * FROM`, `SELECT … FROM` on one line, `DROP TABLE`/`DATABASE`, `TRUNCATE TABLE`, `DELETE FROM`, `INSERT INTO`, `UPDATE <name> SET`, `ALTER TABLE`, `CREATE TABLE`, `MERGE INTO`, `EXEC`/`EXECUTE` of an `sp_`/`xp_` or dot-qualified name; a quote followed by an always-true comparison (`' OR 1=1`); a quote followed by `;` or `--`. Whole words, case ignored. |
| `NoUnsafeCharacters()` | `input.unsafe-characters` | Control characters other than tab, LF and CR; zero-width characters (U+200B–U+200D, U+2060, U+FEFF); bidi embedding, override and isolate characters (U+202A–U+202E, U+2066–U+2069). |
| `ValidIdentifier()` | `input.invalid-identifier` | Anything other than ASCII letters, digits, `_`, `.` and `-`. |
| `OneOf(allowedValues)` | `input.value-not-allowed` | A value not in the list. The comparison ignores case. |
| `IsoCountryCode()` | `input.invalid-country-code` | Anything other than one of the 249 officially assigned ISO 3166-1 alpha-2 codes, in uppercase. The list is built into the package, so the answer does not depend on the host's ICU data. |
| `E164Phone()` | `input.invalid-phone` | Anything other than `+` followed by 2 to 15 digits, the first digit not `0`. |

## ⚙️ Configuration reference

| Setting | Type | Default | Effect |
|---|---|---|---|
| `allowedValues` (`OneOf`) | `IEnumerable<string>` | — (required) | The accepted values, compared ignoring case. |

There is nothing else to set. The 100 ms time limit of the regex checks is fixed and cannot be changed.

## ⚠️ Gotchas & limits

- **Slow input is refused.** `NoScriptMarkup` and `NoSqlInjectionPatterns` run regex checks with a fixed 100 ms time
  limit. A check that runs out counts as a match, so the value is refused with the rule's normal code and message.
  A value whose check does not finish in time is refused even when it holds nothing unsafe.
- **Ordinary sentences can match the SQL rule.** `Please select one from the list`, `Update profile set to private`
  and `delete from my cart` are refused, because the rule matches keyword pairs, not parsed SQL. Use it on fields
  such as search boxes and references, not on free text where people write sentences.
- **A failure is a refusal, never a fix.** No rule trims, escapes or rewrites the value; the request is refused and
  the client must send a clean value.
- **Not a replacement for safe output and queries.** These rules lower the risk at the edge. Keep parameterised
  queries (EF Core does this for you) and encode output for the place it is written to (HTML, a URL, a header);
  a value these rules accept is not safe to concatenate into SQL or HTML.
- **`IsoCountryCode()` is case-sensitive.** `vn` is refused; send or normalise to `VN` before validation.
