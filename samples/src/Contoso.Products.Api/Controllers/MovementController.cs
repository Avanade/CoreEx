namespace Contoso.Products.Api.Controllers;

[ApiController, Route("/api/inventory"), OpenApiTag("Inventory")]
public class MovementController(WebApi webApi, IMovementService service) : ControllerBase
{
    /// <summary>
    /// Gets the tracked inventory adjustment operation name; must match the subscriber-side operation and the <c>AddCoreExOperationType</c> registration.
    /// </summary>
    public const string AdjustOperationName = "inventory-adjust";

    private readonly WebApi _webApi = webApi.ThrowIfNull();
    private readonly IMovementService _service = service.ThrowIfNull();

    [HttpPost("reserve")]
    [Accepts<MovementRequest>]
    [ProducesResponseType<Movement[]>(200)]
    [IdempotencyKey]
    public Task<IActionResult> ReserveAsync(CancellationToken cancellationToken = default) => _webApi.PostAsync<MovementRequest, List<Movement>>(Request, (ro, ct)
        => _service.CreateReservationAsync(ro.Value, ct), HttpStatusCode.OK, cancellationToken: cancellationToken);

    [HttpPost("reservation/{referenceId}/confirm")]
    [ProducesResponseType<Movement[]>(200)]
    public Task<IActionResult> ConfirmReservationAsync(string referenceId, CancellationToken cancellationToken = default) => _webApi.PostAsync<List<Movement>>(Request, (ro, ct)
        => _service.ConfirmReservationAsync(referenceId.Required(), ct), HttpStatusCode.OK, cancellationToken: cancellationToken);

    [HttpPost("reservation/{referenceId}/cancel")]
    [ProducesResponseType<Movement[]>(200)]
    public Task<IActionResult> CancelReservationAsync(string referenceId, CancellationToken cancellationToken = default) => _webApi.PostAsync<List<Movement>>(Request, (ro, ct)
        => _service.CancelReservationAsync(referenceId.Required(), ct), HttpStatusCode.OK, cancellationToken: cancellationToken);

    [HttpPost("adjust")]
    [Accepts<MovementRequest>]
    [ProducesResponseType<Movement[]>(200)]
    [IdempotencyKey]
    public Task<IActionResult> AdjustAsync(CancellationToken cancellationToken = default) => _webApi.PostAsync<MovementRequest, List<Movement>>(Request, (ro, ct)
        => _service.AdjustAsync(ro.Value, ct), HttpStatusCode.OK, cancellationToken: cancellationToken);

    /// <summary>
    /// Accepts an inventory adjustment as a tracked operation: the request is validated, the operation and its self-addressed command are written atomically (operation store + transactional outbox),
    /// and <c>202 Accepted</c> is returned with an <c>Operation-Location</c> to poll; a client may send <c>Prefer: wait=N</c> to wait for the outcome. The command is processed by the Subscribe host.
    /// </summary>
    /// <remarks>The request <see cref="MovementRequest.Id"/> is the operation submission key; a resubmission with the same identifier reconciles to the existing operation rather than creating new work.</remarks>
    [HttpPost("adjust/async")]
    [Accepts<MovementRequest>]
    [PublishTracking]
    [IdempotencyKey]
    public Task<IActionResult> AdjustTrackedAsync([FromServices] MovementRequestValidator validator, CancellationToken cancellationToken = default) =>
        _webApi.PublishAsync(Request, WebApiPublishOptions.Create<MovementRequest>()
            .WithValidator(validator)
            .WithOperationKey((_, v) => v.Id)
            .WithEvent(e => e.WithEntity("inventory").WithAction("adjust")), cancellationToken);   // Default message is a self-addressed command with the request as its value (Key from Id, validated as mandatory).
}
