namespace CoreEx.Operations;

/// <summary>
/// Provides the shared argument validation for an <see cref="IOperationStore"/> implementation.
/// </summary>
/// <remarks>Public members validate their arguments and then invoke the corresponding protected <c>On…Async</c> member, so every provider enforces identical limits.</remarks>
/// <param name="logger">The <see cref="ILogger"/>; required so that every operation expired by <see cref="CleanupAsync"/> is reported.</param>
/// <param name="settings">The <see cref="IHostSettings"/> providing the domain name used to qualify the operation identity.</param>
/// <param name="options">The optional <see cref="OperationStoreOptions"/>.</param>
public abstract class OperationStoreBase(ILogger logger, IHostSettings settings, OperationStoreOptions? options = null) : IOperationStore
{
    private readonly OperationStoreInvoker _invoker = OperationStoreInvoker.Default;

    /// <summary>
    /// Gets the <see cref="OperationStoreOptions"/>.
    /// </summary>
    protected OperationStoreOptions Options { get; } = options ?? new OperationStoreOptions();

    /// <summary>
    /// Gets the <see cref="ILogger"/>.
    /// </summary>
    protected ILogger Logger { get; } = logger.ThrowIfNull();

    /// <summary>
    /// Gets the <see cref="IHostSettings"/>.
    /// </summary>
    protected IHostSettings Settings { get; } = settings.ThrowIfNull();

    /// <inheritdoc/>
    public Task<OperationState?> GetByIdAsync(Guid operationId, CancellationToken cancellationToken = default)
        => _invoker.InvokeAsync(this, (_, ct) => OnGetByIdAsync(RequiredId(operationId), ct), cancellationToken);

    /// <inheritdoc/>
    public Task<OperationState?> GetByKeyAsync(string operationName, CompositeKey key, CancellationToken cancellationToken = default)
        => _invoker.InvokeAsync(this, (_, ct) => OnGetByKeyAsync(DomainName, TenantId, operationName.ThrowIfNullOrWhiteSpace(), key.ToCanonicalString().ThrowIfNullOrWhiteSpace(nameof(key)), ct), cancellationToken);

    /// <inheritdoc/>
    public Task<OperationCreateResult> CreateAsync(string operationName, CompositeKey key, string? initiatedBy = null, string? data = null, CancellationToken cancellationToken = default)
        => CreateAsync(operationName, key, initiatedBy, data, new OperationCreateOptions(), cancellationToken);

    /// <inheritdoc/>
    public Task<OperationCreateResult> CreateAsync(string operationName, CompositeKey key, string? initiatedBy, string? data, OperationCreateOptions options, CancellationToken cancellationToken = default)
    {
        return _invoker.InvokeAsync(this, (_, ct) =>
        {
            options.ThrowIfNull();
            var inactivity = RoundDuration(options.InactivityTimeout ?? Options.InactivityTimeout, nameof(options.InactivityTimeout));
            var retention = RoundDuration(options.TerminalRetention ?? Options.TerminalRetention, nameof(options.TerminalRetention));
            return OnCreateAsync(DomainName, TenantId, operationName.ThrowIfNullOrWhiteSpace(), key.ToCanonicalString().ThrowIfNullOrWhiteSpace(nameof(key)), Bounded(initiatedBy, OperationLimits.MaxInitiatedByLength), data, inactivity, retention, ct);
        }, cancellationToken);
    }

    /// <summary>
    /// Validates and rounds a persisted lifetime up to whole milliseconds.
    /// </summary>
    private static TimeSpan RoundDuration(TimeSpan value, string name)
    {
        if (value <= TimeSpan.Zero || value.Ticks > TimeSpan.MaxValue.Ticks - (TimeSpan.TicksPerMillisecond - 1))
            throw new ArgumentOutOfRangeException(name, "The duration must be positive and representable in whole milliseconds.");

        return TimeSpan.FromTicks(((value.Ticks + TimeSpan.TicksPerMillisecond - 1) / TimeSpan.TicksPerMillisecond) * TimeSpan.TicksPerMillisecond);
    }

    /// <inheritdoc/>
    public Task<OperationClaimResult> ClaimAsync(Guid operationId, string owner, TimeSpan duration, CancellationToken cancellationToken = default)
        => _invoker.InvokeAsync(this, (_, ct) => OnClaimAsync(RequiredId(operationId), Bounded(owner.ThrowIfNullOrWhiteSpace(), OperationLimits.MaxClaimOwnerLength, nameof(owner))!, Positive(duration), ct), cancellationToken);

    /// <inheritdoc/>
    public Task<OperationClaim?> RenewAsync(OperationClaim claim, TimeSpan duration, string? progress = null, CancellationToken cancellationToken = default)
        => _invoker.InvokeAsync(this, (_, ct) => OnRenewAsync(claim.ThrowIfNull(), Positive(duration), Bounded(progress, OperationLimits.MaxProgressLength), ct), cancellationToken);

    /// <inheritdoc/>
    public Task<bool> ReleaseAsync(OperationClaim claim, string? errorCode = null, string? errorMessage = null, CancellationToken cancellationToken = default)
    {
        return _invoker.InvokeAsync(this, (_, ct) =>
        {
            if (errorMessage is not null && errorCode is null)
                throw new ArgumentException("An error message requires an error code.", nameof(errorMessage));

            if (errorCode is not null && string.IsNullOrWhiteSpace(errorCode))
                throw new ArgumentException("The error code must not be empty or whitespace.", nameof(errorCode));

            return OnReleaseAsync(claim.ThrowIfNull(), Bounded(errorCode, OperationLimits.MaxErrorCodeLength), Bounded(errorMessage, OperationLimits.MaxErrorMessageLength), ct);
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<OperationState?> CompleteAsync(OperationClaim claim, OperationCompletion completion, CancellationToken cancellationToken = default)
        => _invoker.InvokeAsync(this, (_, ct) => OnCompleteAsync(claim.ThrowIfNull(), completion.ThrowIfNull(), ct), cancellationToken);

    /// <inheritdoc/>
    public Task<OperationState?> RequestCancelAsync(Guid operationId, CancellationToken cancellationToken = default)
        => _invoker.InvokeAsync(this, (_, ct) => OnRequestCancelAsync(RequiredId(operationId), ct), cancellationToken);

    /// <inheritdoc/>
    public Task<OperationCleanupResult> CleanupAsync(int maxCount, CancellationToken cancellationToken = default)
        => _invoker.InvokeAsync(this, (_, ct) => OnCleanupAsync(maxCount.ThrowIfLessThanOrEqualToZero("The count must be greater than zero."), ct), cancellationToken);

    /// <summary>
    /// Gets the operation by its validated <paramref name="operationId"/>.
    /// </summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="OperationState"/> where found; otherwise, <see langword="null"/>.</returns>
    protected abstract Task<OperationState?> OnGetByIdAsync(Guid operationId, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the operation by its validated complete identity.
    /// </summary>
    /// <param name="domainName">The domain name.</param>
    /// <param name="tenantId">The tenant identifier; <see langword="null"/> where not tenant-scoped.</param>
    /// <param name="operationName">The operation name.</param>
    /// <param name="instanceId">The canonical instance identifier; compared ordinally, including case and trailing spaces.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="OperationState"/> where found; otherwise, <see langword="null"/>.</returns>
    protected abstract Task<OperationState?> OnGetByKeyAsync(string domainName, string? tenantId, string operationName, string instanceId, CancellationToken cancellationToken);

    /// <summary>
    /// Performs the validated <see cref="CreateAsync(string, CompositeKey, string?, string?, OperationCreateOptions, CancellationToken)"/>.
    /// </summary>
    /// <param name="domainName">The domain name.</param>
    /// <param name="tenantId">The tenant identifier; <see langword="null"/> where not tenant-scoped.</param>
    /// <param name="operationName">The operation name.</param>
    /// <param name="instanceId">The canonical instance identifier; compared ordinally, including case and trailing spaces.</param>
    /// <param name="initiatedBy">The initiator identifier.</param>
    /// <param name="data">The opaque JSON extension data.</param>
    /// <param name="inactivityTimeout">The effective inactivity timeout.</param>
    /// <param name="terminalRetention">The effective terminal retention.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="OperationCreateResult"/>.</returns>
    protected abstract Task<OperationCreateResult> OnCreateAsync(string domainName, string? tenantId, string operationName, string instanceId, string? initiatedBy, string? data, TimeSpan inactivityTimeout, TimeSpan terminalRetention, CancellationToken cancellationToken);

    /// <summary>
    /// Performs the validated <see cref="ClaimAsync"/>.
    /// </summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="owner">The owner token.</param>
    /// <param name="duration">The claim duration.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="OperationClaimResult"/>.</returns>
    protected abstract Task<OperationClaimResult> OnClaimAsync(Guid operationId, string owner, TimeSpan duration, CancellationToken cancellationToken);

    /// <summary>
    /// Performs the validated <see cref="RenewAsync"/>.
    /// </summary>
    /// <param name="claim">The held <see cref="OperationClaim"/>.</param>
    /// <param name="duration">The claim duration.</param>
    /// <param name="progress">The optional progress text.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The renewed <see cref="OperationClaim"/>; otherwise, <see langword="null"/>.</returns>
    protected abstract Task<OperationClaim?> OnRenewAsync(OperationClaim claim, TimeSpan duration, string? progress, CancellationToken cancellationToken);

    /// <summary>
    /// Performs the validated <see cref="ReleaseAsync"/>.
    /// </summary>
    /// <param name="claim">The held <see cref="OperationClaim"/>.</param>
    /// <param name="errorCode">The optional retryable error code.</param>
    /// <param name="errorMessage">The optional retryable error message.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><see langword="true"/> where released; otherwise, <see langword="false"/>.</returns>
    protected abstract Task<bool> OnReleaseAsync(OperationClaim claim, string? errorCode, string? errorMessage, CancellationToken cancellationToken);

    /// <summary>
    /// Performs the validated <see cref="CompleteAsync"/>.
    /// </summary>
    /// <param name="claim">The held <see cref="OperationClaim"/>.</param>
    /// <param name="completion">The <see cref="OperationCompletion"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The finished <see cref="OperationState"/>; otherwise, <see langword="null"/>.</returns>
    protected abstract Task<OperationState?> OnCompleteAsync(OperationClaim claim, OperationCompletion completion, CancellationToken cancellationToken);

    /// <summary>
    /// Performs the validated <see cref="RequestCancelAsync"/>.
    /// </summary>
    /// <param name="operationId">The operation identifier.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The resulting <see cref="OperationState"/>; otherwise, <see langword="null"/>.</returns>
    protected abstract Task<OperationState?> OnRequestCancelAsync(Guid operationId, CancellationToken cancellationToken);

    /// <summary>
    /// Performs the validated <see cref="CleanupAsync"/>.
    /// </summary>
    /// <param name="maxCount">The maximum number of operations to expire, and separately the maximum number to purge.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="OperationCleanupResult"/>.</returns>
    /// <remarks>Implementations must invoke <see cref="LogExpired"/> for each operation they expire.</remarks>
    protected abstract Task<OperationCleanupResult> OnCleanupAsync(int maxCount, CancellationToken cancellationToken);

    /// <summary>
    /// Logs a warning that an abandoned operation was expired.
    /// </summary>
    /// <param name="state">The expired <see cref="OperationState"/>.</param>
    /// <param name="previousStatus">The <see cref="OperationStatus"/> before expiry.</param>
    /// <remarks>The operation key and initiator are deliberately not logged as they may contain tenant or caller-supplied values.</remarks>
    protected void LogExpired(OperationState state, OperationStatus previousStatus)
    {
        state.ThrowIfNull();
        Logger.LogWarning("Operation {OperationId} ({OperationName}) expired after inactivity; previous status {PreviousStatus}, attempt {Attempt}, last error {ErrorCode}.",
            state.OperationId, state.OperationName, previousStatus, state.Attempt, state.ErrorCode);
    }

    /// <summary>
    /// Computes the fixed-length identity hash for an operation, suitable for use as a persisted key by any store.
    /// </summary>
    /// <param name="domainName">The domain name.</param>
    /// <param name="tenantId">The optional tenant identifier; <see langword="null"/> is distinct from any non-null value.</param>
    /// <param name="operationName">The operation name.</param>
    /// <param name="instanceId">The canonical instance identifier.</param>
    /// <returns>The <see cref="CompositeKey.CanonicalHashLength"/>-byte hash.</returns>
    /// <remarks>The <see cref="CompositeKey.ToCanonicalHash()"/> of the components in that order; identity is exact and ordinal, including case and trailing spaces, regardless of database collation. Stores should still verify the located identity ordinally to guard against a hash collision.</remarks>
    /// <exception cref="ArgumentException">A component contains an unpaired surrogate.</exception>
    protected static byte[] ComputeKeyHash(string domainName, string? tenantId, string operationName, string instanceId) => CompositeKey.Create(domainName.ThrowIfNull(), tenantId, operationName.ThrowIfNull(), instanceId.ThrowIfNull()).ToCanonicalHash();

    /// <summary>
    /// Gets the validated host domain name.
    /// </summary>
    private string DomainName => Settings.DomainName.ThrowIfNullOrWhiteSpace(nameof(IHostSettings.DomainName));

    /// <summary>
    /// Gets the ambient tenant identifier, treating an empty value as absent.
    /// </summary>
    private static string? TenantId => ExecutionContext.TryGetCurrent(out var ec) && !string.IsNullOrEmpty(ec.TenantId) ? ec.TenantId : null;

    /// <summary>
    /// Validates that the identifier is not empty.
    /// </summary>
    private static Guid RequiredId(Guid operationId, [CallerArgumentExpression(nameof(operationId))] string? paramName = null)
        => operationId != Guid.Empty ? operationId : throw new ArgumentException("The operation identifier must not be empty.", paramName);

    /// <summary>
    /// Validates that the duration is greater than zero.
    /// </summary>
    private static TimeSpan Positive(TimeSpan duration, [CallerArgumentExpression(nameof(duration))] string? paramName = null)
        => duration > TimeSpan.Zero ? duration : throw new ArgumentOutOfRangeException(paramName, "The duration must be greater than zero.");

    /// <summary>
    /// Validates the maximum length of an optional value.
    /// </summary>
    private static string? Bounded(string? value, int maxLength, [CallerArgumentExpression(nameof(value))] string? paramName = null)
        => value is not null && value.Length > maxLength ? throw new ArgumentException($"The value must not exceed {maxLength} characters.", paramName) : value;
}
