namespace Contoso.Orders.Application.Adapters.Processing;

/// <summary>
/// Provides the anti-corruption boundary to the order processing orchestration (the long-running process manager); the Application layer has no knowledge of the orchestration engine.
/// </summary>
public interface IOrderProcessAdapter
{
    /// <summary>
    /// Starts processing the specified order where not already started; the order identifier is the process identity, so a repeated start is a no-op.
    /// </summary>
    /// <param name="orderId">The order identifier.</param>
    /// <param name="ct">The <see cref="CancellationToken"/>.</param>
    /// <returns><see langword="true"/> where started; otherwise, <see langword="false"/> where processing was already started.</returns>
    Task<bool> StartAsync(string orderId, CancellationToken ct = default);
}
