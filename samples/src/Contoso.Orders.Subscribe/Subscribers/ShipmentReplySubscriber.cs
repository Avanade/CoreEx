namespace Contoso.Orders.Subscribe.Subscribers;

/// <summary>
/// Receives the <c>Products</c> warehouse (deferred) reply to the <c>shipment.request</c> command and raises it on the awaiting order process saga (the instance identifier is the reply key; i.e. the order identifier).
/// </summary>
/// <remarks>A reply for an order whose saga no longer exists or has finished (for example, a duplicate) is completed and logged.</remarks>
/// <param name="client">The <see cref="DurableTaskClient"/>.</param>
[ScopedService, Subscribe("contoso.products.shipment.request.v1.reply.*")]
public class ShipmentReplySubscriber(DurableTaskClient client) : DurableReplySubscriber(client) { }
