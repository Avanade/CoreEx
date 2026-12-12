namespace CoreEx.Azure.Functions;

/// <summary>
/// Provides the <see cref="FunctionsServiceBusExtensions.FunctionReceiveAsync(ServiceBusSubscriberBase, ServiceBusReceivedMessage, ServiceBusMessageActions, string, EventSubscriberArgs?, FunctionServiceBusOptions, CancellationToken)"/> options.
/// </summary>
/// <remarks>These are per-Function configuration options and are intended to be created once and reused across invocations.</remarks>
public sealed class FunctionServiceBusOptions
{
    /// <summary>
    /// Gets or sets the maximum delivery count at which a failure that would otherwise be redelivered is instead converted to the <see cref="MaxDeliveryErrorHandling"/>; <see langword="null"/> (default) disables.
    /// </summary>
    /// <remarks>Set to the entity's configured maximum delivery count (or lower); see <see cref="ServiceBusReceiverBase.MessageMaxDeliveryCountDetermination"/>. A value greater than the entity's maximum has no effect as the
    /// broker dead-letters first.
    /// <para>Must be greater than zero; otherwise, an <see cref="ArgumentOutOfRangeException"/> is thrown.</para></remarks>
    public int? MaxDeliveryCount
    {
        get;
        set
        {
            if (value.HasValue)
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value.Value, 0);

            field = value;
        }
    }

    /// <summary>
    /// Gets or sets the <see cref="ErrorHandling"/> to use when the <see cref="MaxDeliveryCount"/> has been reached; defaults to <see cref="ErrorHandling.DeadLetter"/>.
    /// </summary>
    /// <remarks>See <see cref="ServiceBusReceiverBase.IsValidMaxDeliveryErrorHandling"/> for the valid values.</remarks>
    public ErrorHandling MaxDeliveryErrorHandling
    {
        get;
        set => field = value.ThrowWhen(value => !ServiceBusReceiverBase.IsValidMaxDeliveryErrorHandling(value));
    } = ErrorHandling.DeadLetter;
}
