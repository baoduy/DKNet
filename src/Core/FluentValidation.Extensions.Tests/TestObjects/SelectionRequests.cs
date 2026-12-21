using DKNet.SlimBus.Extensions;

namespace FluentValidation.Extensions.Tests.TestObjects;

// Request types the DRK-2757 "guard by selection rule" scenarios drive. None of them carries the guard mark unless
// its name says so, so the new call reaches them through its rule only.

/// <summary>The host's rule from the spec: "every SlimBus command".</summary>
public static class SelectionRules
{
    /// <summary>
    ///     Selects every type that implements <see cref="Fluents.Requests.INoResponse" /> or a closed
    ///     <see cref="Fluents.Requests.IWitResponse{TResponse}" /> (brief §7 slice note 3). Queries are left out.
    /// </summary>
    public static bool EverySlimBusCommand(Type type) =>
        typeof(Fluents.Requests.INoResponse).IsAssignableFrom(type)
        || type.GetInterfaces().Any(i =>
            i.IsGenericType && i.GetGenericTypeDefinition() == typeof(Fluents.Requests.IWitResponse<>));
}

/// <summary>An interface the rule selects; never guarded.</summary>
public interface ICommandMarker : Fluents.Requests.INoResponse;

/// <summary>An abstract record the rule selects; never guarded.</summary>
public abstract record TransferCommandBase : Fluents.Requests.INoResponse;

/// <summary>"create transfer", unmarked.</summary>
public sealed record CreateTransfer(string? Note, decimal Amount) : TransferCommandBase;

/// <summary>"create transfer", marked for the guard (SQL check on, the attribute's default).</summary>
[InputSafetyGuard]
public sealed record MarkedCreateTransfer(string? Note) : Fluents.Requests.IWitResponse<Guid>;

/// <summary>"create transfer", unmarked, with its note marked exempt.</summary>
public sealed record CreateTransferWithExemptNote([property: InputSafetyExempt] string? Note)
    : Fluents.Requests.INoResponse;

/// <summary>An open generic command the rule selects; never guarded.</summary>
public sealed record BulkCommand<T>(IReadOnlyList<T>? Items) : Fluents.Requests.INoResponse;

/// <summary>A struct command, unmarked.</summary>
public struct PingCommand : Fluents.Requests.INoResponse
{
    public string? Note { get; set; }
}

/// <summary>A struct command, unmarked, with its note marked exempt.</summary>
public struct PingCommandWithExemptNote : Fluents.Requests.INoResponse
{
    [InputSafetyExempt]
    public string? Note { get; set; }
}

/// <summary>"get transfers", a SlimBus query: the rule does not select it.</summary>
public sealed record GetTransfers(string? Search, int Page) : Fluents.Queries.IWitResponse<IReadOnlyList<string>>;

public sealed class GetTransfersValidator : AbstractValidator<GetTransfers>
{
    public GetTransfersValidator() =>
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithErrorCode("transfers.page-invalid");
}
