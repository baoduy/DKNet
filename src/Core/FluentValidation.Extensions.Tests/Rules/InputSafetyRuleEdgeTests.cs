namespace FluentValidation.Extensions.Tests.Rules;

/// <summary>
///     Build-stage tests beyond the frozen ATs: the edges of each rule (character ranges, case, line ends,
///     non-ASCII digits), the ISO set itself and the fixed messages.
/// </summary>
public class InputSafetyRuleEdgeTests
{
    [Theory]
    [InlineData("</SCRIPT>", "input.script-markup")]
    [InlineData("<ScRiPt src=x>", "input.script-markup")]
    [InlineData("JavaScript :alert(1)", "input.script-markup")]
    [InlineData("<IFRAME>", "input.script-markup")]
    [InlineData("<svg/onload=alert(1)>", "input.script-markup")]
    [InlineData("<a href=\"x\"onmouseover = go()>", "input.script-markup")]
    [InlineData("<a href='x'onclick=go()>", "input.script-markup")]
    [InlineData("<img src=\"a>b\" onerror=alert(1)>", "input.script-markup")] // I3: '>' inside a quoted value
    [InlineData("<img src='a>b' onerror=alert(1)>", "input.script-markup")]
    [InlineData("<a href=\"x\"\nonclick=go()>", "input.script-markup")]
    [InlineData("jav\tascript:alert(1)", "input.script-markup")] // browsers strip tab, CR and LF in a URL scheme
    [InlineData("java\r\nscript:alert(1)", "input.script-markup")]
    [InlineData("<b title=\"a>b\">bold</b>", null)]
    [InlineData("<a data-onx=1>link</a>", null)] // "on" inside an attribute name is not an event attribute
    [InlineData("<p class=\"online\">hi</p>", null)]
    [InlineData("Meet on=Monday", null)]
    [InlineData("<b>onclick=go()", null)]
    [InlineData("java script", null)]
    public void NoScriptMarkup_Edges(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoScriptMarkup(), value).ShouldHaveOutcome(value, expectedCode);

    [Theory]
    [InlineData("1 union all select name", "input.sql-pattern")]
    [InlineData("select*from Users", "input.sql-pattern")]
    [InlineData("x' or 'a'='a", "input.sql-pattern")]
    [InlineData("x';", "input.sql-pattern")]
    [InlineData("x'--", "input.sql-pattern")]
    [InlineData("x' or 'a'='b", null)]
    [InlineData("x' OR 1=12", null)]
    [InlineData("O'Brien or friends", null)]
    [InlineData("It's fine; really", null)]
    [InlineData("reunion selection", null)]
    [InlineData("reunion select x", null)]
    [InlineData("dropped tables", null)]
    [InlineData("a - b", null)]
    public void NoSqlInjectionPatterns_Edges(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoSqlInjectionPatterns(), value).ShouldHaveOutcome(value, expectedCode);

    [Theory]
    [InlineData("a\u200Cb", "input.unsafe-characters")] // zero-width non-joiner
    [InlineData("a\u200Db", "input.unsafe-characters")] // zero-width joiner
    [InlineData("a\u2060b", "input.unsafe-characters")] // word joiner
    [InlineData("a\u202Ab", "input.unsafe-characters")] // left-to-right embedding
    [InlineData("a\u2066b", "input.unsafe-characters")] // left-to-right isolate
    [InlineData("a\u2069b", "input.unsafe-characters")] // pop directional isolate
    [InlineData("a\u007Fb", "input.unsafe-characters")] // delete
    [InlineData("a\u0085b", "input.unsafe-characters")] // C1 next line
    [InlineData("a\u001Fb", "input.unsafe-characters")] // unit separator
    [InlineData("a\u200Ab", null)] // hair space: visible spacing, not zero-width
    [InlineData("a\u200Eb", null)] // left-to-right mark: not an override
    [InlineData("a\u2029b", null)] // paragraph separator
    [InlineData("a\u206Ab", null)] // after the isolate range
    [InlineData("a\u2065b", null)] // between word joiner and the isolates
    [InlineData("a\u202Fb", null)] // narrow no-break space, after the override range
    [InlineData("a\u2061b", null)] // function application, after word joiner
    [InlineData("a\u2028b", null)] // line separator
    [InlineData("tab\there", null)]
    [InlineData("cr\rhere", null)]
    [InlineData("lf\nhere", null)]
    public void NoUnsafeCharacters_Edges(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoUnsafeCharacters(), value).ShouldHaveOutcome(value, expectedCode);

    [Theory]
    [InlineData("A_z.0-9", null)]
    [InlineData("abc\n", "input.invalid-identifier")]
    [InlineData("١٢٣", "input.invalid-identifier")] // Arabic-Indic digits
    [InlineData("a+b", "input.invalid-identifier")]
    public void ValidIdentifier_Edges(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.ValidIdentifier(), value).ShouldHaveOutcome(value, expectedCode);

    [Theory]
    [InlineData("+12", null)]
    [InlineData("+1", "input.invalid-phone")]
    [InlineData("+6591234567\n", "input.invalid-phone")]
    [InlineData("+65٩١٢٣", "input.invalid-phone")] // Arabic-Indic digits
    [InlineData("6+591234567", "input.invalid-phone")]
    [InlineData("+65a1234567", "input.invalid-phone")]
    [InlineData("++6591234567", "input.invalid-phone")]
    public void E164Phone_Edges(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.E164Phone(), value).ShouldHaveOutcome(value, expectedCode);

    [Fact]
    public void OneOf_NullAllowedValues_Throws() =>
        Should.Throw<ArgumentNullException>(() => RuleProbe.Check(r => r.OneOf(null!), "name"));

    [Fact]
    public void OneOf_AllowedSetIsReadOnce_LaterChangesToTheSourceDoNotApply()
    {
        var allowed = new List<string> { "name" };
        var validator = new InlineValidator<Field>();
        validator.RuleFor(x => x.Value).OneOf(allowed);
        allowed.Add("password");

        validator.Validate(new Field("password")).ShouldHaveOutcome("password", "input.value-not-allowed");
    }

    // The newer and the special-status assignments are in; user-assigned and reserved codes are out.
    [Theory]
    [InlineData("AX", null)]
    [InlineData("BQ", null)]
    [InlineData("CW", null)]
    [InlineData("SS", null)]
    [InlineData("SX", null)]
    [InlineData("AD", null)]
    [InlineData("ZW", null)]
    [InlineData("XK", "input.invalid-country-code")]
    [InlineData("UK", "input.invalid-country-code")]
    [InlineData("EU", "input.invalid-country-code")]
    [InlineData("YU", "input.invalid-country-code")]
    [InlineData("Vn", "input.invalid-country-code")]
    [InlineData("Q", "input.invalid-country-code")]
    public void IsoCountryCode_Edges(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.IsoCountryCode(), value).ShouldHaveOutcome(value, expectedCode);

    [Fact]
    public void IsoCountryCodes_Holds249UppercaseTwoLetterCodes()
    {
        InputSafetyDetectors.IsoCountryCodes.Count.ShouldBe(249);
        InputSafetyDetectors.IsoCountryCodes.ShouldAllBe(c => c.Length == 2 && c.All(char.IsAsciiLetterUpper));
    }

    [Theory]
    [InlineData("input.script-markup", "The value must not contain script markup.")]
    [InlineData("input.sql-pattern", "The value must not contain an SQL-injection pattern.")]
    [InlineData("input.unsafe-characters", "The value must not contain control, zero-width or bidi-override characters.")]
    [InlineData("input.invalid-identifier", "The value may contain only ASCII letters, digits, '_', '.' and '-'.")]
    [InlineData("input.value-not-allowed", "The value is not one of the allowed values.")]
    [InlineData("input.invalid-country-code", "The value must be an uppercase ISO 3166-1 alpha-2 country code.")]
    [InlineData("input.invalid-phone", "The value must be an E.164 phone number: '+' and 2 to 15 digits, not starting with 0.")]
    [InlineData("input.too-deep", "The request is nested more than 16 levels deep.")]
    public void EveryCode_HasItsFixedMessage(string code, string message) =>
        InputSafetyDetectors.Messages[code].ShouldBe(message);
}
