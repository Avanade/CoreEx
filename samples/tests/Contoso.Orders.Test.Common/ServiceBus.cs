namespace Contoso.Orders.Test.Common;

/// <summary>
/// Defines the Service Bus topology used by the Orders tests.
/// </summary>
public static class ServiceBus
{
    /// <summary>
    /// Gets the Orders command queue; commands addressed to the 'orders' domain (including the self-addressed 'order.process' command) and replies to commands sent with 'ReplyTo=orders'.
    /// </summary>
    public const string CommandQueue = "contoso-orders";

    /// <summary>
    /// Gets the Products command queue; used to observe the commands (e.g. 'shipment.request', 'stock.return') sent to the Products warehouse.
    /// </summary>
    public const string ProductsCommandQueue = "contoso-products";

    /// <summary>
    /// Gets the queue topology used by the Orders tests.
    /// </summary>
    public static CreateQueueOptions[] GetQueues() =>
    [
        new CreateQueueOptions(CommandQueue) { RequiresSession = true, MaxDeliveryCount = 10 },
        new CreateQueueOptions(ProductsCommandQueue) { RequiresSession = true }
    ];

    /// <summary>
    /// Gets the topic and subscription topology used by the Orders tests.
    /// </summary>
    public static (CreateTopicOptions Topic, CreateSubscriptionOptions[] Subscriptions)[] GetTopicsAndSubscriptions() =>
    [
        (new CreateTopicOptions("contoso"),
        [
            new CreateSubscriptionOptions("contoso", "orders") { RequiresSession = true },
            new CreateSubscriptionOptions("contoso", "products") { RequiresSession = true },
            new CreateSubscriptionOptions("contoso", "shopping") { RequiresSession = true }
        ])
    ];
}
