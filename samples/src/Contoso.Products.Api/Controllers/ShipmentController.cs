namespace Contoso.Products.Api.Controllers;

/// <summary>
/// Provides the warehouse shipment (fulfilment) actions.
/// </summary>
[ApiController, Route("/api/shipments"), OpenApiTag("Shipments")]
public class ShipmentController(WebApi webApi, IShipmentService service) : ControllerBase
{
    private readonly WebApi _webApi = webApi.ThrowIfNull();
    private readonly IShipmentService _service = service.ThrowIfNull();

    /// <summary>
    /// Dispatches the pending shipment; the requester is replied to (via the transactional outbox) with the dispatched shipment.
    /// </summary>
    [HttpPost("{id}/dispatch")]
    [Accepts<ShipmentDispatchRequest>]
    [ProducesResponseType<Shipment>(200)]
    public Task<IActionResult> DispatchAsync(string id, CancellationToken cancellationToken = default) => _webApi.PostAsync<ShipmentDispatchRequest, Shipment>(Request, (ro, ct)
        => _service.DispatchAsync(id, ro.Value, ct), HttpStatusCode.OK, cancellationToken: cancellationToken);

    /// <summary>
    /// Cancels the pending shipment that cannot be fulfilled; the stock is returned to inventory and the requester is replied to (via the transactional outbox) with the failure reason.
    /// </summary>
    [HttpPost("{id}/cancel")]
    [Accepts<ShipmentCancelRequest>]
    [ProducesResponseType<Shipment>(200)]
    public Task<IActionResult> CancelAsync(string id, CancellationToken cancellationToken = default) => _webApi.PostAsync<ShipmentCancelRequest, Shipment>(Request, (ro, ct)
        => _service.CancelAsync(id, ro.Value, ct), HttpStatusCode.OK, cancellationToken: cancellationToken);
}
