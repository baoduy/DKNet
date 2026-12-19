namespace FluentValidation.Extensions.Tests.Rules;

/// <summary>
///     DRK-2719 Build rows for the wider SQL list (brief §6 R2–R7, §6a D6–D12, §9 Q1), through the per-field rule,
///     which shares the list with the guard. Expected code null = "accepted".
/// </summary>
public class SqlStatementPatternTests
{
    [Theory]
    [InlineData("SELECT a\r\nFROM b", null)] // D6: CRLF between
    [InlineData("SELECT a\rFROM b", null)] // D6: lone CR between
    [InlineData("SELECT a\nFROM b", null)] // D6: LF between
    [InlineData("SELECT a\tFROM b", "input.sql-pattern")] // D7: tab between
    [InlineData("SELECT a     FROM b", "input.sql-pattern")] // D7: several spaces between
    [InlineData("SELECTFROM", null)] // R2: two separate words
    [InlineData("unselect a from b", null)] // R7: boundary before SELECT
    [InlineData("selects a from b", null)] // R7: boundary after SELECT
    [InlineData("select a fromage", null)] // R7: boundary after FROM
    [InlineData("select a wherefrom", null)] // R7: boundary before FROM
    public void SelectFromOnOneLine(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoSqlInjectionPatterns(), value).ShouldHaveOutcome(value, expectedCode);

    [Theory]
    [InlineData("UPDATE x SET", "input.sql-pattern")] // D8
    [InlineData("update dto.Accounts set", "input.sql-pattern")] // D8
    [InlineData("UPDATE _t SET a = 1", "input.sql-pattern")] // R3: '_' first
    [InlineData("UPDATE db.dbo.T SET a = 1", "input.sql-pattern")] // R3: two qualifiers
    [InlineData("update", null)] // D9
    [InlineData("UPDATE a b SET", null)] // D9: two names
    [InlineData("UPDATE 1x SET", null)] // R3: digit first
    [InlineData("UPDATE x. SET", null)] // R3: dot with no name after it
    [InlineData("reupdate x set y", null)] // R7: boundary before UPDATE
    [InlineData("UPDATE x settings", null)] // R7: boundary after SET
    [InlineData("Update v2.0 set x", null)] // Q1: '0' is not a name
    public void UpdateNameSet(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoSqlInjectionPatterns(), value).ShouldHaveOutcome(value, expectedCode);

    [Theory]
    [InlineData("alter table x", "input.sql-pattern")]
    [InlineData("create table x", "input.sql-pattern")]
    [InlineData("merge into x", "input.sql-pattern")]
    [InlineData("realter table x", null)] // R7
    [InlineData("create tables", null)] // R7
    [InlineData("emerge into x", null)] // R7
    [InlineData("merge intone", null)] // R7
    public void AlterCreateTableAndMergeInto(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoSqlInjectionPatterns(), value).ShouldHaveOutcome(value, expectedCode);

    [Theory]
    [InlineData("EXEC sp_who", "input.sql-pattern")] // D10
    [InlineData("execute xp_cmdshell", "input.sql-pattern")] // D10
    [InlineData("EXEC dbo.DoWork", "input.sql-pattern")] // D10
    [InlineData("EXEC _s.x", "input.sql-pattern")] // R6: '_' first
    [InlineData("EXEC dbo._x", "input.sql-pattern")] // R6: '_' first after the dot
    [InlineData("exec", null)] // D11
    [InlineData("Executive summary", null)] // D11, R7
    [InlineData("EXEC asp_who", null)] // R5: boundary before sp_
    [InlineData("EXEC spx", null)] // R5
    [InlineData("execsp_who", null)] // R5: no space after EXEC
    [InlineData("reexec sp_who", null)] // R7: boundary before EXEC
    [InlineData("Exec v1.2 rollout", null)] // Q1: '2' is not a name
    [InlineData("EXEC [dbo].[X]", null)] // Q1: a bracketed name does not match
    [InlineData("EXEC dbo.", null)] // R6: dot with no name after it
    [InlineData("EXEC 1x.y", null)] // R6: digit first
    public void ExecProcedureName(string value, string? expectedCode) =>
        RuleProbe.Check(r => r.NoSqlInjectionPatterns(), value).ShouldHaveOutcome(value, expectedCode);

    [Fact]
    public void ALongLineOfSelectWithNoFromIsAcceptedInsideTheDefaultTimeLimit()
    {
        // D12: one 64 KB line; on a backtracking engine SELECT … FROM rescans the line from every SELECT.
        // A timeout would fail closed and refuse the value, so "accepted" proves the check finished in time.
        var value = string.Concat(Enumerable.Repeat("select ", 64 * 1024 / 7 + 1));
        value.Length.ShouldBeGreaterThanOrEqualTo(64 * 1024);

        RuleProbe.Check(r => r.NoSqlInjectionPatterns(), value).ShouldHaveOutcome(value, null);
    }
}
