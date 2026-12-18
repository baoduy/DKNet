namespace FluentValidation.Extensions.Tests.TestObjects;

// Request types the @unit guard scenarios drive. None of them has a validator of its own, so the only
// IValidator<T> a guarded ServiceCollection can resolve for them is the one AddInputSafetyGuard registers.

[InputSafetyGuard]
public sealed class GuardedOrder
{
    public string? Reference { get; set; }

    public DeliveryAddress? Address { get; set; }

    public List<string?>? Tags { get; set; }

    public string?[]? Lines { get; set; }

    public Dictionary<string, string?>? Metadata { get; set; }

    public List<GuardedOrderItem?>? Items { get; set; }

    public int Quantity { get; set; }
}

public sealed class DeliveryAddress
{
    public string? Street { get; set; }
}

public sealed class GuardedOrderItem
{
    public string? Note { get; set; }
}

[InputSafetyGuard(CheckSqlPatterns = true)]
public sealed class SqlGuardedOrder
{
    public string? Reference { get; set; }
}

[InputSafetyGuard]
public sealed class CreateUserRequest
{
    public string? UserName { get; set; }

    [InputSafetyExempt]
    public string? Password { get; set; }
}

[InputSafetyGuard]
public sealed class NestedOrder
{
    public string? Note { get; set; }

    public NestedOrder? Child { get; set; }
}

/// <summary>Not marked for the guard; has its own validator (R6).</summary>
public sealed class UnmarkedRequest
{
    public string? Note { get; set; }
}

public sealed class UnmarkedRequestValidator : AbstractValidator<UnmarkedRequest>
{
    public UnmarkedRequestValidator() => RuleFor(x => x.Note).MaximumLength(500);
}
