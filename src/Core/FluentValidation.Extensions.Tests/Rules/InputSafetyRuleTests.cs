namespace FluentValidation.Extensions.Tests.Rules;

/// <summary>
///     DRK-2708 §5 @unit rule outlines. One [Theory] per Scenario Outline; each InlineData row is one Examples
///     row (expected code null = "accepted"). Rows marked D2/D4/D5 are the brief's §6a additions.
/// </summary>
public class InputSafetyRuleTests
{
    // Scenario Outline: The No-script-markup rule
    [Theory]
    [InlineData("O'Brien", null)]
    [InlineData("5 < 6", null)]
    [InlineData("I <3 this", null)]
    [InlineData("<b>bold</b>", null)]
    [InlineData("<script>alert(1)</script>", "input.script-markup")]
    [InlineData("text</script>", "input.script-markup")]
    [InlineData("<iframe src=x>", "input.script-markup")]
    [InlineData("<object data=x>", "input.script-markup")]
    [InlineData("<embed src=x>", "input.script-markup")]
    [InlineData("javascript:alert(1)", "input.script-markup")]
    [InlineData("<img src=x onerror=alert(1)>", "input.script-markup")]
    [InlineData("<div onclick=go()>", "input.script-markup")]
    public void TheNoScriptMarkupRule(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoScriptMarkup(), value).ShouldHaveOutcome(value, expectedCode);

    // Scenario Outline: The No-SQL-injection-patterns rule
    [Theory]
    [InlineData("Please select your country", null)]
    [InlineData("Please update my address", null)]
    [InlineData("drop", null)]
    [InlineData("1 UNION SELECT name", "input.sql-pattern")]
    [InlineData("SELECT * FROM Users", "input.sql-pattern")]
    [InlineData("DROP TABLE Customers", "input.sql-pattern")]
    [InlineData("drop table customers", "input.sql-pattern")]
    [InlineData("DROP DATABASE Shop", "input.sql-pattern")]
    [InlineData("TRUNCATE TABLE Orders", "input.sql-pattern")]
    [InlineData("Please delete from my cart", "input.sql-pattern")]
    [InlineData("INSERT INTO Users", "input.sql-pattern")]
    [InlineData("x' OR '1'='1", "input.sql-pattern")]
    [InlineData("x' OR 1=1", "input.sql-pattern")]
    [InlineData("x'; SHUTDOWN", "input.sql-pattern")]
    [InlineData("x' --", "input.sql-pattern")]
    public void TheNoSqlInjectionPatternsRule(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoSqlInjectionPatterns(), value).ShouldHaveOutcome(value, expectedCode);

    // DRK-2719 Scenario Outline: The per-field SQL rule uses the same wider list
    [Theory]
    [InlineData("SELECT Name FROM dto.Accounts", "input.sql-pattern")]
    [InlineData("UPDATE dto.Accounts SET Balance = 0", "input.sql-pattern")]
    [InlineData("EXEC sp_who", "input.sql-pattern")]
    [InlineData("DROP TABLE Customers", "input.sql-pattern")]
    [InlineData("Exec team meeting", null)]
    public void ThePerFieldSqlRuleUsesTheSameWiderList(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoSqlInjectionPatterns(), value).ShouldHaveOutcome(value, expectedCode);

    // Scenario Outline: The No-unsafe-characters rule
    [Theory]
    [InlineData("Hoàng Văn Đức", null)]
    [InlineData("O'Brien", null)]
    [InlineData("line one\n\tline two", null)] // a 2-line note with a tab
    [InlineData("line1\r\nline2", null)] // D2: carriage return
    [InlineData("admin​", "input.unsafe-characters")] // zero-width space
    [InlineData("abc\0", "input.unsafe-characters")] // null character
    [InlineData("abc\u0007", "input.unsafe-characters")] // bell character
    [InlineData("﻿abc", "input.unsafe-characters")] // starting with a byte-order mark
    [InlineData("ab‮c", "input.unsafe-characters")] // right-to-left override
    public void TheNoUnsafeCharactersRule(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoUnsafeCharacters(), value).ShouldHaveOutcome(value, expectedCode);

    // Scenario Outline: The Identifier rule
    [Theory]
    [InlineData("steven_h", null)]
    [InlineData("order-01", null)]
    [InlineData("a.b", null)]
    [InlineData("steven h", "input.invalid-identifier")]
    [InlineData("a;b", "input.invalid-identifier")]
    [InlineData("Đức", "input.invalid-identifier")] // D4: a Unicode letter is not ASCII
    public void TheIdentifierRule(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.ValidIdentifier(), value).ShouldHaveOutcome(value, expectedCode);

    // Scenario Outline: The One-of-the-allowed-values rule
    [Theory]
    [InlineData("Name", null)]
    [InlineData("createdOn", null)]
    [InlineData("password", "input.value-not-allowed")]
    public void TheOneOfTheAllowedValuesRule(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.OneOf(["name", "createdOn"]), value).ShouldHaveOutcome(value, expectedCode);

    // D8: an empty allowed set refuses every non-empty value.
    [Theory]
    [InlineData("name")]
    [InlineData("password")]
    public void OneOf_EmptyAllowedSet_RefusesEveryNonEmptyValue(string value) =>
        RuleProbe.Check(r => r.OneOf([]), value).ShouldHaveOutcome(value, "input.value-not-allowed");

    // Scenario Outline: The ISO-country-code rule
    [Theory]
    [InlineData("VN", null)]
    [InlineData("SG", null)]
    [InlineData("XX", "input.invalid-country-code")]
    [InlineData("vn", "input.invalid-country-code")]
    [InlineData("VNM", "input.invalid-country-code")]
    public void TheIsoCountryCodeRule(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.IsoCountryCode(), value).ShouldHaveOutcome(value, expectedCode);

    // Scenario Outline: The E.164-phone-number rule
    [Theory]
    [InlineData("+6591234567", null)]
    [InlineData("+65", null)]
    [InlineData("+123456789012345", null)]
    [InlineData("+1234567890123456", "input.invalid-phone")]
    [InlineData("91234567", "input.invalid-phone")]
    [InlineData("+65 9123 4567", "input.invalid-phone")]
    [InlineData("+0123", "input.invalid-phone")]
    [InlineData("+6", "input.invalid-phone")] // D5: 1 digit
    public void TheE164PhoneNumberRule(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.E164Phone(), value).ShouldHaveOutcome(value, expectedCode);

    // Scenario Outline: Every rule lets an empty or missing value pass
    [Theory]
    [InlineData("No-script-markup", "empty")]
    [InlineData("No-script-markup", "missing")]
    [InlineData("No-SQL-injection-patterns", "empty")]
    [InlineData("No-SQL-injection-patterns", "missing")]
    [InlineData("No-unsafe-characters", "empty")]
    [InlineData("No-unsafe-characters", "missing")]
    [InlineData("Identifier", "empty")]
    [InlineData("Identifier", "missing")]
    [InlineData("One-of-the-allowed-values", "empty")]
    [InlineData("One-of-the-allowed-values", "missing")]
    [InlineData("ISO-country-code", "empty")]
    [InlineData("ISO-country-code", "missing")]
    [InlineData("E.164-phone-number", "empty")]
    [InlineData("E.164-phone-number", "missing")]
    public void EveryRuleLetsAnEmptyOrMissingValuePass(string rule, string state)
    {
        Func<IRuleBuilder<Field, string?>, IRuleBuilderOptions<Field, string?>> attach = rule switch
        {
            "No-script-markup" => r => r.NoScriptMarkup(),
            "No-SQL-injection-patterns" => r => r.NoSqlInjectionPatterns(),
            "No-unsafe-characters" => r => r.NoUnsafeCharacters(),
            "Identifier" => r => r.ValidIdentifier(),
            "One-of-the-allowed-values" => r => r.OneOf(["name", "createdOn"]),
            "ISO-country-code" => r => r.IsoCountryCode(),
            "E.164-phone-number" => r => r.E164Phone(),
            _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, null)
        };
        var value = state == "empty" ? string.Empty : null;

        RuleProbe.Check(attach, value).ShouldHaveOutcome(value, null);
    }
}
