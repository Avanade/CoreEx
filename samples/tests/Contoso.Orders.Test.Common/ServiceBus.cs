namespace Contoso.Orders.Test.Common;

/// <summary>
/// Defines the Service Bus topology used by the Orders tests.
/// </summary>
public static class ServiceBus
{
    /// <summary>
    /// Gets the Orders command queue; commands addressed to the 'orders' domain (including the self-addressed 'order.process' command).
    /// </summary>
    public const string CommandQueue = "contoso-orders";

    /// <summary>
    /// Gets the queue topology used by the Orders tests.
    /// </summary>
    public static CreateQueueOptions[] GetQueues() =>
    [
        new CreateQueueOptions(CommandQueue) { RequiresSession = true, MaxDeliveryCount = 10 }
    ];

    /// <summary>
    /// Gets the topic and subscription topology used by the Orders tests.
    /// </summary>
    public static (CreateTopicOptions Topic, CreateSubscriptionOptions[] Subscriptions)[] GetTopicsAndSubscriptions() =>
    [
        (new CreateTopicOptions("contoso"),
        [
            new CreateSubscriptionOptions("contoso", "products") { RequiresSession = true },
            new CreateSubscriptionOptions("contoso", "shopping") { RequiresSession = true }
        ])
    ];
}
