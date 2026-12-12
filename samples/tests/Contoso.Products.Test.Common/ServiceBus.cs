namespace Contoso.Products.Test.Common;

/// <summary>
/// Defines the Service Bus topology used by the Products tests.
/// </summary>
public static class ServiceBus
{
    /// <summary>
    /// Gets the reply queue used to observe replies addressed to Shopping.
    /// </summary>
    public const string ReplyQueue = "contoso-shopping";

    /// <summary>
    /// Gets the queue topology used by the Products tests.
    /// </summary>
    public static CreateQueueOptions[] GetQueues() =>
    [
        new CreateQueueOptions("contoso-products") { RequiresSession = true },
        new CreateQueueOptions(ReplyQueue) { RequiresSession = true }
    ];

    /// <summary>
    /// Gets the topic and subscription topology used by the Products tests.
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
