namespace CoreEx.Database.Operations;

/// <summary>
/// Executes tracked CloudEvent commands within a fenced relational unit-of-work transaction.
/// </summary>
/// <remarks>Register in the existing subscriber behavior collection so it wraps transaction-sensitive handlers and behaviors; observational behaviors may wrap it outside. No preceding behavior may start the unit-of-work transaction or perform business writes that must be atomic with operation completion. The generic pipeline does not enforce registration or ordering. If omitted or bypassed, business effects may commit without operation completion. Untracked messages pass through unchanged. The operation store and unit of work must use the same scoped database; any used outbox must expose the same binding.
/// Claims and failure updates are independent of the business transaction. Handler work on other connections or external systems is not made atomic by this behavior.</remarks>
public sealed class DatabaseOperationSubscriberBehavior : ISubscriberBehavior
{
    /// <summary>
    /// Gets or sets the claim duration; defaults to one minute.
    /// </summary>
    /// <remarks>The claim is renewed periodically using a real <see cref="TimeProvider"/>. The database determines whether a claim is still valid.</remarks>
    public TimeSpan ClaimDuration { get; set; } = TimeSpan.FromMinutes(1);

    /// <inheritdoc/>
    public async Task<Result> InvokeAsync(EventSubscriberArgs args, SubscriberBehaviorDelegate next, CancellationToken cancellationToken)
    {
        var @event = args.Event;
        var tracked = args.CloudEvent is not null && OperationMessageMetadata.HasAny(args.CloudEvent) || (@event is not null && @event.DataRepresentation == MessageRepresentation.CloudEvent && OperationMessageMetadata.HasAny(@event));
        if (!tracked)
            return await next(cancellationToken).ConfigureAwait(false);

        var context = ExecutionContext.TryGetCurrent(out var current) ? current : null;
        var services = context?.ServiceProvider;
        var logger = services?.GetService<ILogger<DatabaseOperationSubscriberBehavior>>() ?? NullLogger<DatabaseOperationSubscriberBehavior>.Instance;

        try
        {
            if (@event is null || args.IsNative || args.CloudEvent is null || @event.DataRepresentation != MessageRepresentation.CloudEvent)
                return SubscriberBehaviorResult.DeadLetter("Tracked operations require a CloudEvent command.");

            if (!OperationMessageMetadata.Matches(args.CloudEvent, @event))
                return SubscriberBehaviorResult.DeadLetter("Tracked operation metadata was not preserved by event conversion.");

            if (context is null || services is null || args.Owner is null)
                return SubscriberBehaviorResult.Redeliver("Tracked operation execution requires a scoped execution context.");

            if (!@event.Attributes.TryGetValue("operationid", out var idValue) || idValue is not string idText
                || !Guid.TryParseExact(idText, "D", out var operationId) || operationId == Guid.Empty
                || !@event.Attributes.TryGetValue("operationname", out var nameValue) || nameValue is not string operationName || string.IsNullOrWhiteSpace(operationName))
                return SubscriberBehaviorResult.DeadLetter("Tracked operation metadata is missing or invalid.");

            if (@event.Attributes.TryGetValue("operationstartby", out var startBy) && (startBy is not string text || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)))
                return SubscriberBehaviorResult.DeadLetter("Tracked operation metadata is invalid.");

            var duration = ClaimDuration;
            if (duration <= TimeSpan.Zero)
                throw new InvalidOperationException("The tracked operation claim duration must be positive.");

            var settings = services.GetRequiredService<IHostSettings>();
            var store = services.GetRequiredService<IOperationStore>();
            if (services.GetRequiredService<IUnitOfWork>() is not IDatabaseUnitOfWork unitOfWork || store is not IDatabaseBound storeBinding || !ReferenceEquals(unitOfWork.Database, storeBinding.Database) || unitOfWork.Database.CurrentTransaction is not null)
                return SubscriberBehaviorResult.DeadLetter("Tracked operation processing requires an outermost unit of work and operation store bound to the same scoped database.");

            var tenant = string.IsNullOrEmpty(context.TenantId) ? null : context.TenantId;
            var eventTenant = string.IsNullOrEmpty(@event.TenantId) ? null : @event.TenantId;
            var state = await store.GetByIdAsync(operationId, cancellationToken).ConfigureAwait(false);
            if (state is null || !Matches(state, operationId, operationName, settings.DomainName, tenant, eventTenant))
                return SubscriberBehaviorResult.DeadLetter("Tracked operation state is missing or does not match the command scope.");

            if (state.IsFinished)
                return Finished(state);

            // Claim owners must remain unique even when an application customizes Runtime identifier generation.
            var claimed = await store.ClaimAsync(operationId, Guid.NewGuid().ToString("N"), duration, cancellationToken).ConfigureAwait(false);
            if (claimed.Outcome == OperationClaimOutcome.Busy)
                return SubscriberBehaviorResult.Redeliver("The tracked operation is already claimed.");

            if (claimed.State is not { } claimedState || !Matches(claimedState, operationId, operationName, settings.DomainName, tenant, eventTenant))
                return SubscriberBehaviorResult.DeadLetter("Tracked operation state disappeared or changed before the claim.");

            if (claimed.Outcome == OperationClaimOutcome.Finished)
                return Finished(claimedState);

            if (claimed.Outcome != OperationClaimOutcome.Claimed || claimed.Claim is null)
                return SubscriberBehaviorResult.Redeliver("The tracked operation could not be claimed.");

            var claim = claimed.Claim;
            if (claim.CancelRequested)
                return await CompleteCancelledAsync(store, claim, cancellationToken).ConfigureAwait(false);

            return await ExecuteAsync(args, next, unitOfWork, store, claim, duration, services.GetService<TimeProvider>() ?? TimeProvider.System, logger, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (ex.IsCanceledBy(cancellationToken))
        {
            return ex;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Tracked operation processing could not establish a safe outcome; the delivery must be retried or recovered.");
            return new EventSubscriberRedeliveryException("Tracked operation processing could not establish a safe outcome.", ex);
        }
    }

    /// <summary>
    /// Verifies the operation and envelope identity against the host and current tenant.
    /// </summary>
    private static bool Matches(OperationState? state, Guid operationId, string operationName, string? domain, string? tenant, string? eventTenant)
        => state is not null && state.OperationId == operationId && !string.IsNullOrWhiteSpace(domain)
            && string.Equals(state.DomainName, domain, StringComparison.Ordinal)
            && string.Equals(state.OperationName, operationName, StringComparison.Ordinal)
            && string.Equals(state.TenantId, tenant, StringComparison.Ordinal)
            && string.Equals(eventTenant, tenant, StringComparison.Ordinal);

    /// <summary>
    /// Determines the settlement for an already-finished operation without executing its handler.
    /// </summary>
    private static Result Finished(OperationState state)
        => state.Status == OperationStatus.Expired || (state.Status == OperationStatus.Failed && state.ErrorCode == "DeadLetter")
            ? SubscriberBehaviorResult.DeadLetter("The tracked operation has already finished unsuccessfully.")
            : SubscriberBehaviorResult.Skip("The tracked operation has already finished.");

    /// <summary>
    /// Runs one claimed business attempt and records its outcome only after the transaction finishes.
    /// </summary>
    private static async Task<Result> ExecuteAsync(EventSubscriberArgs args, SubscriberBehaviorDelegate next, IDatabaseUnitOfWork unitOfWork, IOperationStore store,
        OperationClaim claim, TimeSpan duration, TimeProvider timeProvider, ILogger logger, CancellationToken cancellationToken)
    {
        var database = unitOfWork.Database;
        await using var lease = new OperationLease(store, claim, duration, timeProvider, cancellationToken);
        var completionWritten = false;
        var completionRefused = false;
        Result result;

        try
        {
            result = await unitOfWork.TransactionAsync<Result>(async ct =>
            {
                var transaction = database.CurrentTransaction;
                if (transaction is null || !ReferenceEquals(transaction.Connection, database.Connection))
                    return new EventSubscriberDeadLetterException("The tracked operation unit of work did not start its own database transaction.");

                args.BeginOperation(lease.SetProgressAsync);
                try
                {
                    var work = await next(lease.Token).ConfigureAwait(false);
                    await lease.StopAsync().ConfigureAwait(false);

                    if (cancellationToken.IsCancellationRequested)
                        return new OperationCanceledException(cancellationToken);

                    if (lease.Error is not null || lease.Lost || lease.CancelRequested)
                        return SubscriberBehaviorResult.Redeliver("The tracked operation claim could not be completed.");

                    if (work.IsFailure)
                        return work;

                    // A deferred reply would complete the operation before the deferred work finishes; the rejection also rolls back the stored reply context.
                    if (args.IsReplyDeferred)
                        return new EventSubscriberDeadLetterException("A deferred reply is not supported within a tracked operation.");

                    if (!ReferenceEquals(transaction, database.CurrentTransaction) || !ReferenceEquals(transaction.Connection, database.Connection))
                        return new EventSubscriberDeadLetterException("The tracked operation business transaction changed during execution.");

                    if (unitOfWork.Outbox is { } outbox && (outbox.Count > 0 || outbox.HasBeenPublished) && (outbox is not IDatabaseBound outboxBinding || !ReferenceEquals(outboxBinding.Database, database)))
                        return new EventSubscriberDeadLetterException("The tracked operation outbox is not bound to the business database.");

                    var completed = await store.CompleteAsync(claim, OperationCompletion.Succeeded(args.OperationResultLocation, args.OperationResultData), ct).ConfigureAwait(false);
                    if (completed is null)
                    {
                        completionRefused = true;
                        return SubscriberBehaviorResult.Redeliver("The tracked operation completion fence was lost or cancelled.");
                    }

                    completionWritten = true;
                    return Result.Success;
                }
                finally
                {
                    args.EndOperation();
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = ex;
        }
        finally
        {
            await lease.StopAsync().ConfigureAwait(false);
        }

        if (result.IsSuccess && completionWritten)
            return result;

        if (cancellationToken.IsCancellationRequested)
            return new OperationCanceledException(cancellationToken);

        if (database.CurrentTransaction is not null)
            throw new InvalidOperationException("The tracked operation unit of work did not release its transaction.");

        var state = await store.GetByIdAsync(claim.OperationId, cancellationToken).ConfigureAwait(false);
        if (completionWritten && state?.Status == OperationStatus.Succeeded)
            return Result.Success;

        if (state is null)
            return SubscriberBehaviorResult.Redeliver("The tracked operation state is unavailable after the business attempt.");

        if (state.IsFinished)
            return Finished(state);

        if (state.CancelRequestedOn is not null || lease.CancelRequested)
            return await CompleteCancelledAsync(store, claim, cancellationToken).ConfigureAwait(false);

        if (lease.Error is not null)
            logger.LogWarning(lease.Error, "Renewal failed for tracked operation {OperationId}; the business transaction was not reported as successful.", claim.OperationId);

        if (completionWritten || completionRefused || lease.Lost || lease.Error is not null || result.IsSuccess)
        {
            await store.ReleaseAsync(claim, "Retry", "The operation outcome requires retry or recovery.", cancellationToken).ConfigureAwait(false);
            return SubscriberBehaviorResult.Redeliver("The tracked operation outcome requires retry or recovery.");
        }

        var handling = (result.Error as IEventSubscriberException)?.ErrorHandling;
        if (handling is ErrorHandling.DeadLetter or ErrorHandling.CompleteAsSilent or ErrorHandling.CompleteAsInformation or ErrorHandling.CompleteAsWarning or ErrorHandling.CompleteAsError)
        {
            var code = handling == ErrorHandling.DeadLetter ? "DeadLetter" : "Failed";
            if (await store.CompleteAsync(claim, OperationCompletion.Failed(code, "The operation could not be completed."), cancellationToken).ConfigureAwait(false) is null)
                return SubscriberBehaviorResult.Redeliver("The tracked operation failure could not be recorded.");

            return result;
        }

        if (!await store.ReleaseAsync(claim, "Retry", "The operation will be retried.", cancellationToken).ConfigureAwait(false))
            return SubscriberBehaviorResult.Redeliver("The tracked operation claim was lost before retry could be recorded.");

        if (result.Error is IEventSubscriberException { ErrorHandling: ErrorHandling.Retry })
            return SubscriberBehaviorResult.Redeliver("The tracked operation will be retried.", result.Error);

        return result.Error is IEventSubscriberException ? result : SubscriberBehaviorResult.Redeliver("The tracked operation will be retried.", result.Error);
    }

    /// <summary>
    /// Completes a cooperatively cancelled operation while its claim is still held.
    /// </summary>
    private static async Task<Result> CompleteCancelledAsync(IOperationStore store, OperationClaim claim, CancellationToken cancellationToken)
        => await store.CompleteAsync(claim, OperationCompletion.Cancelled(), cancellationToken).ConfigureAwait(false) is null
            ? SubscriberBehaviorResult.Redeliver("The tracked operation cancellation could not be recorded.")
            : SubscriberBehaviorResult.Skip("The tracked operation was cancelled.");

    /// <summary>
    /// Maintains a claim independently of the business transaction and exposes cooperative cancellation.
    /// </summary>
    private sealed class OperationLease : IAsyncDisposable
    {
        private readonly IOperationStore _store;
        private readonly OperationClaim _claim;
        private readonly TimeSpan _duration;
        private readonly CancellationTokenSource _stop = new();
        private readonly CancellationTokenSource _business;
        private readonly Task _heartbeat;
        private Exception? _error;
        private int _lost;
        private int _cancelRequested;

        /// <summary>
        /// Initializes the lease and starts its heartbeat.
        /// </summary>
        public OperationLease(IOperationStore store, OperationClaim claim, TimeSpan duration, TimeProvider timeProvider, CancellationToken cancellationToken)
        {
            _store = store;
            _claim = claim;
            _duration = duration;
            _business = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var interval = TimeSpan.FromTicks(Math.Min(TimeSpan.FromDays(1).Ticks, Math.Max(1, duration.Ticks / 3)));
            _heartbeat = HeartbeatAsync(interval, timeProvider);
        }

        /// <summary>
        /// Gets the cancellation token passed to business processing.
        /// </summary>
        public CancellationToken Token => _business.Token;

        /// <summary>
        /// Indicates whether renewal observed a lost claim.
        /// </summary>
        public bool Lost => Volatile.Read(ref _lost) != 0;

        /// <summary>
        /// Indicates whether renewal observed a cancellation request.
        /// </summary>
        public bool CancelRequested => Volatile.Read(ref _cancelRequested) != 0;

        /// <summary>
        /// Gets the first renewal error, where present.
        /// </summary>
        public Exception? Error => Volatile.Read(ref _error);

        /// <summary>
        /// Persists user-safe progress and extends the claim.
        /// </summary>
        public async Task SetProgressAsync(string? progress, CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(Token, cancellationToken);

            try
            {
                await RenewAsync(progress, linked.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!linked.IsCancellationRequested)
            {
                RecordError(ex);
                throw;
            }
        }

        /// <summary>
        /// Stops renewal before the business transaction locks the completion row.
        /// </summary>
        public async Task StopAsync()
        {
            _stop.Cancel();
            await _heartbeat.ConfigureAwait(false);
        }

        /// <summary>
        /// Periodically renews the claim using independently committed store operations.
        /// </summary>
        private async Task HeartbeatAsync(TimeSpan interval, TimeProvider timeProvider)
        {
            try
            {
                while (true)
                {
                    await Task.Delay(interval, timeProvider, _stop.Token).ConfigureAwait(false);
                    await RenewAsync(null, _stop.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                RecordError(ex);
            }
        }

        /// <summary>
        /// Renews and propagates lost ownership or a cooperative cancellation request.
        /// </summary>
        private async Task RenewAsync(string? progress, CancellationToken cancellationToken)
        {
            var renewed = await _store.RenewAsync(_claim, _duration, progress, cancellationToken).ConfigureAwait(false);

            if (renewed is null)
            {
                Interlocked.Exchange(ref _lost, 1);
                _business.Cancel();
                return;
            }

            if (renewed.CancelRequested)
            {
                Interlocked.Exchange(ref _cancelRequested, 1);
                _business.Cancel();
            }
        }

        /// <summary>
        /// Records a renewal failure and requests that the handler stop.
        /// </summary>
        private void RecordError(Exception exception)
        {
            Interlocked.CompareExchange(ref _error, exception, null);
            _business.Cancel();
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            await StopAsync().ConfigureAwait(false);
            _stop.Dispose();
            _business.Dispose();
        }
    }
}
