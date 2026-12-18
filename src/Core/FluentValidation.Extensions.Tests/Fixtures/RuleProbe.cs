using FluentValidation.Results;

namespace FluentValidation.Extensions.Tests.Fixtures;

/// <summary>A one-field model a single rule is attached to.</summary>
public sealed record Field(string? Value);

/// <summary>
///     Runs one rule against one value, and asserts a result against the spec's Examples column
///     (<c>accepted</c> → <paramref name="expectedCode" /> is <see langword="null" />).
/// </summary>
public static class RuleProbe
{
    public static ValidationResult Check(
        Func<IRuleBuilder<Field, string?>, IRuleBuilderOptions<Field, string?>> rule,
        string? value)
    {
        var validator = new InlineValidator<Field>();
        rule(validator.RuleFor(x => x.Value));
        return validator.Validate(new Field(value));
    }

    /// <summary>
    ///     <paramref name="expectedCode" /> null: no error. Otherwise exactly one error, with that code, on
    ///     <paramref name="expectedPath" />, and a message that does not repeat <paramref name="value" /> (R3).
    /// </summary>
    public static void ShouldHaveOutcome(
        this ValidationResult result,
        string? value,
        string? expectedCode,
        string expectedPath = nameof(Field.Value))
    {
        if (expectedCode is null)
        {
            result.Errors.ShouldBeEmpty();
            return;
        }

        var failure = result.Errors.ShouldHaveSingleItem();
        failure.ErrorCode.ShouldBe(expectedCode);
        failure.PropertyName.ShouldBe(expectedPath);
        if (!string.IsNullOrEmpty(value))
            failure.ErrorMessage.ShouldNotContain(value);
    }
}
