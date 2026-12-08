namespace CoreEx.AspNetCore.Operations;

/// <summary>
/// Holds the registered policies for an operation message type.
/// </summary>
/// <param name="OperationName">The stable persisted operation name.</param>
/// <param name="MessageType">The initiating message type.</param>
/// <param name="CancellationEnabled">Whether cooperative cancellation is enabled.</param>
/// <param name="AuthorizeAsync">The optional type-specific authorization callback.</param>
/// <param name="MapError">The optional safe error mapper.</param>
/// <param name="RetryAfter">The optional retry-delay policy.</param>
/// <param name="WaitSettings">The optional bounded-wait policy.</param>
/// <param name="AnonymousAllowed">Whether an unauthenticated caller may own and observe the operation.</param>
internal sealed record OperationTypeDefinition(
    string OperationName,
    Type MessageType,
    bool CancellationEnabled,
    Func<ExecutionContext, OperationState, CancellationToken, Task<bool>>? AuthorizeAsync,
    Func<OperationState, OperationError>? MapError,
    Func<OperationState, TimeSpan>? RetryAfter,
    OperationWaitSettings? WaitSettings,
    bool AnonymousAllowed);
