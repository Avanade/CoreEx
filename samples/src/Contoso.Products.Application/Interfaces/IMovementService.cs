namespace Contoso.Products.Application.Interfaces;

public interface IMovementService
{
    /// <summary>
    /// Creates a reservation for inventory movement(s); inventory is adjusted, but still requires confirmation to be finalized.
    /// </summary>
    Task<List<Movement>> CreateReservationAsync(MovementRequest request, CancellationToken ct = default);

    /// <summary>
    /// Confirms a reservation for inventory movement(s); inventory is finalized and cannot be canceled after this step.
    /// </summary>
    Task<List<Movement>> ConfirmReservationAsync(string referenceId, CancellationToken ct = default);

    /// <summary>
    /// Cancels a reservation and reverses any inventory adjustments made during the reservation.
    /// </summary>
    Task<List<Movement>> CancelReservationAsync(string referenceId, CancellationToken ct = default);

    /// <summary>
    /// Adjusts inventory movement(s) directly without creating a reservation; inventory is adjusted immediately and cannot be canceled.
    /// </summary>
    Task<List<Movement>> AdjustAsync(MovementRequest request, CancellationToken ct = default);

    /// <summary>
    /// Returns the stock issued for the specified reference (e.g. a checked-out basket whose order or shipment was subsequently cancelled) to inventory.
    /// </summary>
    /// <param name="referenceId">The original issue (reservation) reference identifier.</param>
    /// <returns>The resulting (cancelled or receipt) movements; empty where nothing remains to be returned.</returns>
    /// <remarks>A still-pending reservation (i.e. its confirmation has not yet been processed) is cancelled; otherwise, the confirmed issues are reversed by receipt movements with the <see cref="GetReturnReferenceId(string)"/>.
    /// This is idempotent: a return that has already been performed is not repeated.</remarks>
    Task<List<Movement>> ReturnStockAsync(string referenceId, CancellationToken ct = default);

    /// <summary>
    /// Gets the reference identifier used for the receipt movements that return the stock issued for the specified <paramref name="referenceId"/>.
    /// </summary>
    /// <param name="referenceId">The original issue (reservation) reference identifier.</param>
    /// <returns>The return reference identifier.</returns>
    static string GetReturnReferenceId(string referenceId) => $"{referenceId.ThrowIfNullOrEmpty()}:return";
}