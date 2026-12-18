namespace FluentValidation.Extensions.Tests.Rules;

/// <summary>
///     Scenario: A check that runs past the time limit refuses the value (D9), plus the brief's D10 row for the
///     SQL rule. Both drive the internal TimeSpan seam (§3 row 3) with a 1-tick limit and a long HARMLESS value:
///     the value would be accepted if the check finished, so only fail-closed handling can refuse it.
/// </summary>
public class TimeLimitTests
{
    private static readonly TimeSpan OneTick = TimeSpan.FromTicks(1);

    [Fact]
    public void ACheckThatRunsPastTheTimeLimitRefusesTheValue()
    {
        var value = string.Concat(Enumerable.Repeat("<b>bold</b> I <3 this ", 100_000));

        RuleProbe.Check(r => r.NoScriptMarkup(OneTick), value).ShouldHaveOutcome(value, "input.script-markup");
    }

    [Fact]
    public void NoSqlInjectionPatterns_CheckRunsPastTheTimeLimit_RefusesTheValue()
    {
        var value = string.Concat(Enumerable.Repeat("Please select your country ", 100_000));

        RuleProbe.Check(r => r.NoSqlInjectionPatterns(OneTick), value).ShouldHaveOutcome(value, "input.sql-pattern");
    }
}
