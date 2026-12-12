namespace CoreEx.Azure.Messaging.ServiceBus.Abstractions;

/// <summary>
/// Provides the base Azure Service Bus receiver functionality including underlying <typeparamref name="TSubscriber"/>.
/// </summary>
/// <param name="client">The <see cref="ServiceBusClient"/>.</param>
/// <param name="options">The <see cref="ServiceBusReceiverOptionsBase"/>.</param>
/// <param name="serviceProvider">The <see cref="IServiceProvider"/>.</param>
/// <param name="logger">The <see cref="ILogger"/>.</param>
public abstract class ServiceBusReceiverBase<TSubscriber>(ServiceBusClient client, ServiceBusReceiverOptionsBase options, IServiceProvider serviceProvider, ILogger<ServiceBusReceiverBase<TSubscriber>> logger)
    : ServiceBusReceiverBase(client, options, serviceProvider, logger) where TSubscriber : ServiceBusSubscriberBase
{
    private const string _destination = "destination";

    /// <inheritdoc/>
    protected sealed async override Task<Result> OnProcessMessageAsync(ServiceBusReceivedMessage message, IServiceBusMessageActions actions, CancellationToken cancellationToken)
    {
        // Get a resilience context from the pool to use for this execution.
        var ctx = ResilienceContextPool.Shared.Get(cancellationToken);

        // Wrapper for the resilience context to ensure it is returned to the pool after execution, even in the case of an exception.
        try
        {
            return await CoreEx.ExecutionContext.RunScopedAsync(ServiceProvider, async (ec, scopedCancellationToken) =>
            {
                var scopedServiceProvider = ec.ServiceProvider.ThrowIfNull();

                // Instantiate and configure the execution context.
                Options.ExecutionContextConfigure?.Invoke(ec);

                // Get the subscriber to process the message.
                var subscriber = Options.SubscriberServiceKey is null
                    ? scopedServiceProvider.GetRequiredService<TSubscriber>()
                    : scopedServiceProvider.GetRequiredKeyedService<TSubscriber>(Options.SubscriberServiceKey);

                // Set the resilience property within the context for access during processing.
                ctx.Properties.Set(ServiceBusReceiverResiliency.ResiliencePropertyKey, this);

                // Execute the receive with resiliency; the arguments are per delivery and reused across the resiliency attempts.
                var esa = new EventSubscriberArgs();
                var recorder = new ServiceBusSettlementRecorder(actions);
                Exception? error = null;
                var cancelled = false;
                var paused = false;

                try
                {
                    var result = await Options.MessageResiliency.ExecuteAsync<Result, (TSubscriber Subscriber, ServiceBusReceivedMessage Message, EventSubscriberArgs Args, ServiceBusReceiverBase Owner)>(async static (ctx, state) =>
                    {
                        // Invoke the subscriber's receive to process the message.
                        Result result;
                        try
                        {
                            result = await state.Subscriber.ReceiveAsync(state.Message, state.Args, ctx.CancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            // Capture any exception as a Result for standardized handling.
                            result = Result.Fail(ex);
                        }

                        // A cancellation attributable to this receive's own token (e.g. shutdown) must bubble up unclassified; it must not be converted (and logged) as per the configured UnhandledErrorHandling (e.g. DeadLetter).
                        if (result.IsFailure && result.Error.IsCanceledBy(ctx.CancellationToken))
                            return result;

                        // Determine where unhandled what the final error handling will be; otherwise, success.
                        return MessageUnhandledErrorDetermination(result, state.Owner.Options, state.Owner.Logger);
                    }, ctx, (subscriber, message, esa, this)).ConfigureAwait(false);

                    // On success complete the message and exit.
                    if (result.IsSuccess)
                    {
                        await recorder.CompleteMessageAsync(cancellationToken).ConfigureAwait(false);
                        return result;
                    }

                    // A cancellation attributable to *this* receive's own cancellationToken (e.g. a host/processor shutdown) is intended to bubble up unclassified (see CoreEx.Events.Subscribing.EventSubscriberBase);
                    // do not log it as an unhandled error nor attempt any message action using the very token that just got cancelled (which the Azure SDK would likely reject immediately) - simply let the message be
                    // left for natural redelivery once its lock expires.
                    if (result.Error.IsCanceledBy(cancellationToken))
                    {
                        cancelled = true;
                        return result;
                    }

                    // Handle the error accordingly; a) retry error conversion, b) invoke message action, then c) pause where critical.
                    var determined = MessageMaxDeliveryCountDetermination(MessageRetryErrorDetermination(result, Options, Logger), message.DeliveryCount, Options.MaxDeliveryCount, Options.MaxDeliveryErrorHandling, Logger);
                    error = determined.Error;

                    return await determined
                        .OnFailureAsync(r => MessageErrorActionAsync(r.Error!, recorder, cancellationToken))
                        .OnFailureAsync(async r =>
                        {
                            if (r.Error is IEventSubscriberException esex && esex.ErrorHandling == ErrorHandling.Catastrophic && Options.PauseReceiverOnCatastrophicError)
                            {
                                if (Logger.IsEnabled(LogLevel.Critical))
                                    Logger.LogCritical(r.Error, "A Catastrophic error has occurred within the service bus receiver for subscriber '{SubscriberTypeName}'. Abandoning the message and pausing the receiver.", typeof(TSubscriber).Name);

                                await recorder.AbandonMessageAsync(r.Error, cancellationToken: cancellationToken).ConfigureAwait(false);
                                paused = true;

                                // Do not await the pause as we want to allow the message to be abandoned and the error logged without delay.
                                _ = Task.Run(async () =>
                                {
                                    try
                                    {
                                        await PauseAsync("A Catastrophic error occurred within the service bus receiver.", default).ConfigureAwait(false);
                                    }
                                    catch (Exception ex)
                                    {
                                        // This pause is the receiver's own protective mechanism for a Catastrophic error; a failure here must not be silently lost as an unobserved task exception.
                                        if (Logger.IsEnabled(LogLevel.Error))
                                            Logger.LogError(ex, "Service bus receiver pause following a Catastrophic error failed; the receiver may not have been paused as expected.");
                                    }
                                });
                            }
                            else
                            {
                                // Basically unhandled, and we don't really have any other course of action other than to abandon the message and log the error.
                                if (Logger.IsEnabled(LogLevel.Error))
                                    Logger.LogError(r.Error, "An unhandled error has occurred within the service bus receiver for subscriber '{SubscriberTypeName}'. Abandoning the message.", typeof(TSubscriber).Name);

                                await recorder.AbandonMessageAsync(r.Error, cancellationToken: cancellationToken).ConfigureAwait(false);
                            }
                        }).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // Record the failure for the disposition; the exception itself is rethrown unchanged.
                    if (recorder.SettlementError is null && ex.IsCanceledBy(cancellationToken))
                        cancelled = true;
                    else
                        error ??= recorder.SettlementError is null ? ex : null;

                    throw;
                }
                finally
                {
                    // Notify the participating behaviors once per delivery, after the settlement decision has been applied; failures are logged and suppressed by the subscriber.
                    await subscriber.NotifyDispositionAsync(esa, recorder.CreateDisposition(error, cancelled, paused), cancellationToken).ConfigureAwait(false);
                }
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Return the context to the pool to ensure it is available for reuse and to prevent memory leaks.
            ResilienceContextPool.Shared.Return(ctx);
        }
    }
}
