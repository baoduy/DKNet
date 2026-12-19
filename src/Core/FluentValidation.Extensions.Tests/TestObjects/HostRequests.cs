namespace FluentValidation.Extensions.Tests.TestObjects;

// Request types the @integration scenarios post to InputSafetyTestHost.

/// <summary>"create customer" whose note is checked for script markup.</summary>
public sealed class CheckedCustomerRequest
{
    public string? Name { get; set; }

    public string? Note { get; set; }
}

public sealed class CheckedCustomerRequestValidator : AbstractValidator<CheckedCustomerRequest>
{
    public CheckedCustomerRequestValidator() => RuleFor(x => x.Note).NoScriptMarkup();
}

/// <summary>"create customer" that is not marked for the guard and whose note has no new rule.</summary>
public sealed class CreateCustomerRequest
{
    public string? Name { get; set; }

    public string? Note { get; set; }
}

public sealed class CreateCustomerRequestValidator : AbstractValidator<CreateCustomerRequest>
{
    public CreateCustomerRequestValidator() =>
        RuleFor(x => x.Name).NotEmpty().WithErrorCode("customer.name-required");
}

/// <summary>"create order", marked for the guard, with its own validator.</summary>
[InputSafetyGuard]
public sealed class CreateOrderRequest
{
    public string? CustomerName { get; set; }

    public string? Reference { get; set; }

    public string? Note { get; set; }

    [InputSafetyExempt]
    public string? RichText { get; set; }

    public List<GuardedOrderItem>? Items { get; set; }
}

public sealed class CreateOrderRequestValidator : AbstractValidator<CreateOrderRequest>
{
    public CreateOrderRequestValidator() =>
        RuleFor(x => x.CustomerName).NotEmpty().WithErrorCode("order.customer-name-required");
}

/// <summary>"create order", marked for the guard, with no validator of its own.</summary>
[InputSafetyGuard]
public sealed class UnvalidatedOrderRequest
{
    public string? Reference { get; set; }
}

/// <summary>"import ticket", marked for the guard with the SQL check turned off.</summary>
[InputSafetyGuard(CheckSqlPatterns = false)]
public sealed class ImportTicketRequest
{
    public string? Body { get; set; }
}

/// <summary>"lookup customer", not marked for the guard.</summary>
public sealed class LookupCustomerRequest
{
    public string? Name { get; set; }
}
