namespace CoreEx.AspNetCore.Operations;

/// <summary>
/// Configures behavior for one registered asynchronous operation type.
/// </summary>
/// <typeparam name="TMessage">The message type.</typeparam>
public sealed class OperationTypeOptions<TMessage>
{
    /// <summary>
    /// Gets or sets whether clients may request cooperative cancellation.
    /// </summary>
    public bool CancellationEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the optional type-specific authorization callback; invoked with the current <see cref="ExecutionContext"/> after the owner check succeeds.
    /// </summary>
    public Func<ExecutionContext, OperationState, CancellationToken, Task<bool>>? AuthorizeAsync { get; set; }

    /// <summary>
    /// Gets or sets the optional safe error mapper.
    /// </summary>
    public Func<OperationState, OperationError>? MapError { get; set; }

    /// <summary>
    /// Gets or sets the optional type-specific retry-delay policy for non-terminal status responses.
    /// </summary>
    public Func<OperationState, TimeSpan>? RetryAfter { get; set; }

    /// <summary>
    /// Gets the optional bounded-wait policy.
    /// </summary>
    internal OperationWaitSettings? WaitSettings { get; private set; }

    /// <summary>
    /// Indicates whether an unauthenticated caller may own and observe this operation type.
    /// </summary>
    internal bool AnonymousAllowed { get; private set; }

    /// <summary>
    /// Sets whether an unauthenticated caller (<see cref="AuthenticationType.Unauthenticated"/>, for example <see cref="AuthenticationUser.Anonymous"/>) may publish, read and cancel this operation type.
    /// </summary>
    /// <param name="allow">Indicates whether anonymous ownership is allowed; must be explicitly specified (it can be conditional, for example per environment).</param>
    /// <returns>This configuration for fluent chaining.</returns>
    /// <remarks>Disabled by default: ownership fails closed and an unauthenticated caller receives <c>401</c> on publish and <c>404</c> on read/cancel. When allowed, ownership is the anonymous user's <see cref="AuthenticationUser.UserName"/>, which is typically shared by all anonymous callers; the unguessable operation identifier then acts as a bearer capability, and anonymous callers reusing the same operation key share the same operation. Authenticated and anonymous owners remain isolated from each other, and any <see cref="AuthorizeAsync"/> policy still applies.</remarks>
    public OperationTypeOptions<TMessage> AllowAnonymous(bool allow)
    {
        AnonymousAllowed = allow;
        return this;
    }

    /// <summary>
    /// Enables honoring <c>Prefer: wait=N</c> for this operation type.
    /// </summary>
    /// <param name="maxWait">The operation-specific maximum wait; defaults to ten seconds and is also bounded by <see cref="OperationsOptions.MaxWait"/>.</param>
    /// <param name="initialPollDelay">The first polling delay; defaults to 100 milliseconds.</param>
    /// <param name="maxPollDelay">The maximum adaptive polling delay; defaults to one second.</param>
    /// <returns>This configuration for fluent chaining.</returns>
    /// <remarks>Waiting is disabled unless this method is called. It is advisory and may still be ignored when the acceptance transaction cannot be confirmed as complete.</remarks>
    public OperationTypeOptions<TMessage> WithPreferWait(TimeSpan? maxWait = null, TimeSpan? initialPollDelay = null, TimeSpan? maxPollDelay = null)
    {
        var maximum = maxWait ?? TimeSpan.FromSeconds(10);
        var initial = initialPollDelay ?? TimeSpan.FromMilliseconds(100);
        var interval = maxPollDelay ?? TimeSpan.FromSeconds(1);
        OperationsOptions.ValidateWaitDuration(maximum, nameof(maxWait), allowZero: false);
        OperationsOptions.ValidateWaitDuration(initial, nameof(initialPollDelay), allowZero: false);
        OperationsOptions.ValidateWaitDuration(interval, nameof(maxPollDelay), allowZero: false);
        if (initial > interval)
            throw new ArgumentOutOfRangeException(nameof(initialPollDelay), "The initial polling delay cannot exceed the maximum polling delay.");

        WaitSettings = new OperationWaitSettings(maximum, initial, interval);
        return this;
    }
}
