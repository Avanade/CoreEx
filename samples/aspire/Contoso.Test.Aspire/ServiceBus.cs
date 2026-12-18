namespace Contoso.Test.Aspire;

public static class ServiceBus
{
    public static CreateQueueOptions[]? GetQueues() =>
    [
        new CreateQueueOptions("contoso-products") { RequiresSession = true },
        new CreateQueueOptions(Contoso.Orders.Test.Common.ServiceBus.CommandQueue) { RequiresSession = true, MaxDeliveryCount = 10 }
    ];

    public static (CreateTopicOptions Topic, CreateSubscriptionOptions[] Subscriptions)[]? GetTopicsAndSubscriptions() =>
    [
        (new CreateTopicOptions("contoso"),
        [
            new CreateSubscriptionOptions("contoso", "shopping") { RequiresSession = true },
            new CreateSubscriptionOptions("contoso", "products") { RequiresSession = true },
            new CreateSubscriptionOptions("contoso", "orders") { RequiresSession = true },
            new CreateSubscriptionOptions("contoso", Contoso.Customers.Test.Common.ServiceBus.ObservationSubscription) { RequiresSession = true }
        ])
    ];
}
