namespace CoreEx.DurableTask;

/// <summary>
/// Adds CoreEx exception classification to Durable Task failure details.
/// </summary>
/// <remarks>Register this provider as a singleton in the Durable Task worker services. The Durable Task Scheduler worker and the Azure Functions Durable extension both use this service to populate
/// <see cref="TaskFailureDetails.Properties"/>.</remarks>
public sealed class CoreExExceptionPropertiesProvider : IExceptionPropertiesProvider
{
    internal const string IsTransientPropertyName = "coreex.isTransient";
    internal const string IsErrorPropertyName = "coreex.isError";
    internal const string ErrorTypePropertyName = "coreex.errorType";
    internal const string ErrorCodePropertyName = "coreex.errorCode";
    internal const string RetryAfterMillisecondsPropertyName = "coreex.retryAfterMilliseconds";

    /// <inheritdoc/>
    public IDictionary<string, object?>? GetExceptionProperties(Exception exception)
    {
        exception.ThrowIfNull();
        if (exception is not CoreEx.Abstractions.IExtendedException extendedException)
            return null;

        return new Dictionary<string, object?>
        {
            [IsTransientPropertyName] = extendedException.IsTransient,
            [IsErrorPropertyName] = extendedException.IsError,
            [ErrorTypePropertyName] = extendedException.ErrorType,
            [ErrorCodePropertyName] = extendedException.ErrorCode,
            [RetryAfterMillisecondsPropertyName] = extendedException.RetryAfter?.TotalMilliseconds
        };
    }
}
