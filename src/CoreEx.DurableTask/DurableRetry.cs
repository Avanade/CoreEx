namespace CoreEx.DurableTask;

/// <summary>
/// Creates Durable Task retry options using CoreEx exception classification.
/// </summary>
public static class DurableRetry
{
    private static readonly Type[] _defaultNonRetriableExceptionTypes = [typeof(ArgumentException), typeof(InvalidOperationException)];

    /// <summary>
    /// Gets the shared default activity retry options created by <see cref="CreateOptions"/>.
    /// </summary>
    public static TaskOptions DefaultOptions { get; } = CreateOptions();

    /// <summary>
    /// Creates activity retry options that retry transient CoreEx exceptions and unclassified failures, while failing fast on known CoreEx errors and configured exception types.
    /// </summary>
    /// <param name="maxNumberOfAttempts">The maximum number of activity attempts, including the initial attempt.</param>
    /// <param name="firstRetryInterval">The delay before the first retry; defaults to five seconds.</param>
    /// <param name="backoffCoefficient">The multiplier applied to each subsequent retry delay.</param>
    /// <param name="nonRetriableExceptionTypes">Exception types that fail fast; defaults to <see cref="ArgumentException"/> and <see cref="InvalidOperationException"/>.</param>
    /// <returns>Configured <see cref="TaskOptions"/> for an activity call.</returns>
    /// <remarks>Configured non-retriable types fail fast anywhere in the failure chain. Otherwise, transient classification takes precedence over <see cref="CoreEx.Abstractions.IExtendedException.IsError"/>.
    /// A persisted <c>IsTransient</c> flag takes precedence over the <see cref="TransientException"/> type for that failure. A flagged non-transient CoreEx error fails fast; a flagged CoreEx exception with
    /// <c>IsError == false</c>, an unclassified exception, or a transient exception is retried. Where Durable Task failure properties are unavailable, <see cref="TransientException"/> is retried and other
    /// <see cref="CoreEx.Abstractions.ExtendedException"/> types fail fast. Activities must be idempotent because retries may execute them more than once.</remarks>
    public static TaskOptions CreateOptions(int maxNumberOfAttempts = 3, TimeSpan? firstRetryInterval = null, double backoffCoefficient = 2, IReadOnlyCollection<Type>? nonRetriableExceptionTypes = null)
    {
        var exceptionTypes = (nonRetriableExceptionTypes ?? _defaultNonRetriableExceptionTypes).ToArray();
        if (exceptionTypes.Any(type => type is null || !typeof(Exception).IsAssignableFrom(type)))
            throw new ArgumentException("All non-retriable types must derive from Exception.", nameof(nonRetriableExceptionTypes));

        var policy = new RetryPolicy(maxNumberOfAttempts, firstRetryInterval ?? TimeSpan.FromSeconds(5), backoffCoefficient)
        {
            HandleFailure = failure => ShouldRetry(failure, exceptionTypes)
        };

        return TaskOptions.FromRetryPolicy(policy);
    }

    /// <summary>
    /// Determines whether the failure should be retried using serialized CoreEx flags and type-based fallbacks.
    /// </summary>
    private static bool ShouldRetry(TaskFailureDetails failure, Type[] nonRetriableExceptionTypes)
    {
        var chain = GetFailureChain(failure).ToArray();
        if (chain.Any(item => nonRetriableExceptionTypes.Any(item.IsCausedBy)))
            return false;

        if (chain.Any(item => GetBooleanProperty(item, CoreExExceptionPropertiesProvider.IsTransientPropertyName) ?? item.IsCausedBy<TransientException>()))
            return true;

        if (chain.Any(item => GetBooleanProperty(item, CoreExExceptionPropertiesProvider.IsErrorPropertyName) == true))
            return false;

        if (chain.Any(item => GetBooleanProperty(item, CoreExExceptionPropertiesProvider.IsErrorPropertyName) == false))
            return true;

        if (chain.Any(item => item.IsCausedBy<CoreEx.Abstractions.ExtendedException>()))
            return false;

        return true;
    }

    /// <summary>
    /// Enumerates the failure and its inner failures.
    /// </summary>
    private static IEnumerable<TaskFailureDetails> GetFailureChain(TaskFailureDetails failure)
    {
        for (TaskFailureDetails? current = failure; current is not null; current = current.InnerFailure)
            yield return current;
    }

    /// <summary>
    /// Reads a boolean failure property from either a native boolean or a JSON boolean value.
    /// </summary>
    private static bool? GetBooleanProperty(TaskFailureDetails failure, string propertyName)
    {
        if (failure.Properties?.TryGetValue(propertyName, out var value) != true)
            return null;

        if (value is bool boolean)
            return boolean;

        if (value is JsonElement { ValueKind: JsonValueKind.True })
            return true;

        if (value is JsonElement { ValueKind: JsonValueKind.False })
            return false;

        return null;
    }
}
