namespace Contoso.Products.Api.Controllers;

/// <summary>
/// Provides the warehouse shipment (fulfilment) queries.
/// </summary>
[ApiController, Route("/api/shipments"), OpenApiTag("Shipments")]
public class ShipmentReadController(WebApi webApi, IShipmentReadService service) : ControllerBase
{
    private readonly WebApi _webApi = webApi.ThrowIfNull();
    private readonly IShipmentReadService _service = service.ThrowIfNull();

    /// <summary>
    /// Gets the shipment.
    /// </summary>
    [HttpGet("{id}")]
    [ProducesResponseType<Shipment>(200)]
    [ProducesResponseType(404)]
    public Task<IActionResult> GetAsync(string id, CancellationToken cancellationToken = default) => _webApi.GetAsync(Request, (_, ct) => _service.GetAsync(id, ct), cancellationToken: cancellationToken);

    /// <summary>
    /// Queries the shipments; for example, <c>?$filter=status eq 'P'</c> for those pending dispatch.
    /// </summary>
    [HttpGet()]
    [ProducesResponseType<Shipment[]>(200)]
    [Query, Paging(supportsCount: true)]
    public Task<IActionResult> QueryAsync(CancellationToken cancellationToken = default) => _webApi.GetAsync(Request, (ro, ct)
        => _service.QueryAsync(ro.QueryArgs, ro.PagingArgs, ct), HttpStatusCode.OK, cancellationToken: cancellationToken);
}
