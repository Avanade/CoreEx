namespace CoreEx.AspNetCore.Operations;

/// <summary>
/// Holds the configured bounded-wait policy for an operation type.
/// </summary>
/// <param name="MaxWait">The operation-specific maximum wait.</param>
/// <param name="InitialPollDelay">The initial delay between polls.</param>
/// <param name="MaxPollDelay">The maximum delay between polls.</param>
internal sealed record OperationWaitSettings(TimeSpan MaxWait, TimeSpan InitialPollDelay, TimeSpan MaxPollDelay);
