namespace CoreEx.Azure.Messaging.ServiceBus.Abstractions;

public abstract partial class ServiceBusReceiverBase
{
    /// <summary>
    /// Gets or sets the maximum text length used by <see cref="FormatText(string?, string?)"/>.
    /// </summary>
    /// <remarks>Default is '<c>512</c>'.</remarks>
    public static int MaxFormatTextLength { get; set; } = 512;

    /// <summary>
    /// Formats the <paramref name="text"/> for the likes of logging, etc., truncating to <see cref="MaxFormatTextLength"/> characters.
    /// </summary>
    /// <param name="text">The text to format.</param>
    /// <param name="default">The default where the <paramref name="text"/> is <see langword="null"/>.</param>
    /// <returns>The formatted text.</returns>
    public static string? FormatText(string? text, string? @default = null) => text?[..Math.Min(text.Length, MaxFormatTextLength)] ?? @default;

    /// <summary>
    /// Provides a standardized/reusable means for actioning known exceptions in a consistent manner.
    /// </summary>
    /// <param name="exception">The exception that occurred.</param>
    /// <param name="actions">The <see cref="IServiceBusMessageActions"/> to perform message actions.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="Result"/> of the error handling operation.</returns>
    /// <remarks>Where the <paramref name="exception"/> has been actioned then the returned <see cref="Result"/> will be <see cref="Result.IsSuccess"/>; otherwise, <see cref="Result.IsFailure"/>.</remarks>
    public static async Task<Result> MessageErrorActionAsync(Exception exception, IServiceBusMessageActions actions, CancellationToken cancellationToken)
    {
        if (exception.ThrowIfNull() is IEventSubscriberException esex)
        {
            switch (esex.ErrorHandling)
            {
                case ErrorHandling.CompleteAsSilent:
                case ErrorHandling.CompleteAsInformation:
                case ErrorHandling.CompleteAsWarning:
                case ErrorHandling.CompleteAsError:
                    await actions.CompleteMessageAsync(cancellationToken).ConfigureAwait(false);
                    return Result.Success;

                case ErrorHandling.Retry:
                    await actions.AbandonMessageAsync(exception, cancellationToken).ConfigureAwait(false);
                    return Result.Success;

                case ErrorHandling.DeadLetter:
                    await actions.DeadLetterMessageAsync(exception, cancellationToken).ConfigureAwait(false);
                    return Result.Success;

                default:
                    return exception;
            }
        }
        else
            return exception;
    }

    /// <summary>
    /// Logs the conversion of an exception to a different handling as per the configured options; e.g. retry to dead-letter, etc.
    /// </summary>
    private static Exception LogConversion(ILogger logger, Exception exception)
    {
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation(exception, "{ConversionMessage}", exception.Message);

        return exception;
    }

    /// <summary>
    /// Determine the final handling of an exhausted retry error based on the configured options.
    /// </summary>
    protected static Result MessageRetryErrorDetermination(Result result, ServiceBusReceiverOptionsBase options, ILogger logger)
    {
        static Result HandleAsPerConfiguredOptions(Exception exception, ServiceBusReceiverOptionsBase options, ILogger logger)
        {
            return options.RetryErrorHandling switch
            {
                ErrorHandling.DeadLetter => LogConversion(logger, new EventSubscriberDeadLetterException("Service bus receiver has converted Retry error to DeadLetter (as configured).", exception)),
                ErrorHandling.Catastrophic => LogConversion(logger, new EventSubscriberCatastrophicException("Service bus receiver has converted Retry error to Catastrophic (as configured).", exception)),
                _ => exception
            };
        }

        return result.OnFailure(r =>
        {
            if (r.Error is IEventSubscriberException esex)
                return esex.ErrorHandling == ErrorHandling.Retry ? HandleAsPerConfiguredOptions(r.Error, options, logger) : r.Error;
            else
                return HandleAsPerConfiguredOptions(r.Error, options, logger);
        });
    }

    /// <summary>
    /// Indicates whether the <paramref name="errorHandling"/> is valid for a maximum delivery count conversion (see <see cref="MessageMaxDeliveryCountDetermination"/>).
    /// </summary>
    /// <param name="errorHandling">The <see cref="ErrorHandling"/>.</param>
    /// <returns><see langword="true"/> where <see cref="ErrorHandling.DeadLetter"/>, <see cref="ErrorHandling.Catastrophic"/>, <see cref="ErrorHandling.CompleteAsSilent"/>, <see cref="ErrorHandling.CompleteAsInformation"/>,
    /// <see cref="ErrorHandling.CompleteAsWarning"/> or <see cref="ErrorHandling.CompleteAsError"/>; otherwise, <see langword="false"/>.</returns>
    public static bool IsValidMaxDeliveryErrorHandling(ErrorHandling errorHandling) => errorHandling is ErrorHandling.DeadLetter or ErrorHandling.Catastrophic
        or ErrorHandling.CompleteAsSilent or ErrorHandling.CompleteAsInformation or ErrorHandling.CompleteAsWarning or ErrorHandling.CompleteAsError;

    /// <summary>
    /// Determines whether a failure that would otherwise result in redelivery is instead converted to the <paramref name="maxDeliveryErrorHandling"/> as the message has reached the <paramref name="maxDeliveryCount"/>.
    /// </summary>
    /// <param name="result">The determined <see cref="Result"/>.</param>
    /// <param name="deliveryCount">The <see cref="ServiceBusReceivedMessage.DeliveryCount"/>.</param>
    /// <param name="maxDeliveryCount">The maximum delivery count; <see langword="null"/> disables.</param>
    /// <param name="maxDeliveryErrorHandling">The <see cref="ErrorHandling"/> to convert to (see <see cref="IsValidMaxDeliveryErrorHandling"/>).</param>
    /// <param name="logger">The <see cref="ILogger"/>.</param>
    /// <returns>The <paramref name="result"/>; or, the converted failure.</returns>
    /// <remarks>Only failures that would otherwise be abandoned are converted: an <see cref="IEventSubscriberException"/> with an <see cref="ErrorHandling.Retry"/> or <see cref="ErrorHandling.None"/> handling, or an
    /// unclassified exception. <see cref="ErrorHandling.Catastrophic"/> and all other handling is unchanged. Converting the final allowed delivery enables a terminal settlement (and therefore a corresponding
    /// disposition) where the broker would otherwise dead-letter the message without the receiver's knowledge.</remarks>
    public static Result MessageMaxDeliveryCountDetermination(Result result, int deliveryCount, int? maxDeliveryCount, ErrorHandling maxDeliveryErrorHandling, ILogger logger)
    {
        logger.ThrowIfNull();
        if (!IsValidMaxDeliveryErrorHandling(maxDeliveryErrorHandling))
            throw new ArgumentOutOfRangeException(nameof(maxDeliveryErrorHandling), maxDeliveryErrorHandling, "Error handling is not valid for a maximum delivery count conversion.");

        if (result.IsSuccess || !maxDeliveryCount.HasValue || deliveryCount < maxDeliveryCount.Value)
            return result;

        if (result.Error is IEventSubscriberException esex && esex.ErrorHandling is not (ErrorHandling.Retry or ErrorHandling.None))
            return result;

        var message = $"Service bus receiver has converted error to {maxDeliveryErrorHandling} as the maximum delivery count ({maxDeliveryCount.Value}) has been reached.";
        return maxDeliveryErrorHandling switch
        {
            ErrorHandling.DeadLetter => LogConversion(logger, new EventSubscriberDeadLetterException(message, result.Error)),
            ErrorHandling.Catastrophic => LogConversion(logger, new EventSubscriberCatastrophicException(message, result.Error)),
            _ => LogCompletion(logger, maxDeliveryErrorHandling, new EventSubscriberHandledException(maxDeliveryErrorHandling, message, result.Error))
        };
    }

    /// <summary>
    /// Logs the conversion of an exception to a completion at the level corresponding to the <paramref name="errorHandling"/>.
    /// </summary>
    private static Exception LogCompletion(ILogger logger, ErrorHandling errorHandling, Exception exception)
    {
        var level = errorHandling switch
        {
            ErrorHandling.CompleteAsInformation => LogLevel.Information,
            ErrorHandling.CompleteAsWarning => LogLevel.Warning,
            ErrorHandling.CompleteAsError => LogLevel.Error,
            _ => LogLevel.None
        };

        if (level != LogLevel.None && logger.IsEnabled(level))
            logger.Log(level, exception, "{ConversionMessage}", exception.Message);

        return exception;
    }

    /// <summary>
    /// Determine the final handling of an unhandled error based on the configured options.
    /// </summary>
    protected static Result MessageUnhandledErrorDetermination(Result result, ServiceBusReceiverOptionsBase options, ILogger logger)
    {
        static Result HandleAsPerConfiguredOptions(Exception exception, ServiceBusReceiverOptionsBase options, ILogger logger)
        {
            return options.UnhandledErrorHandling switch
            {
                ErrorHandling.Retry => LogConversion(logger, new EventSubscriberRetryException("Service bus receiver has converted Unhandled to Retry error (as configured).", exception)),
                ErrorHandling.DeadLetter => LogConversion(logger, new EventSubscriberDeadLetterException("Service bus receiver has converted Unhandled error to DeadLetter (as configured).", exception)),
                ErrorHandling.Catastrophic => LogConversion(logger, new EventSubscriberCatastrophicException("Service bus receiver has converted Unhandled error to Catastrophic (as configured).", exception)),
                _ => exception
            };
        }

        return result.OnFailure(r =>
        {
            if (r.Error is IEventSubscriberException esex)
                return esex.ErrorHandling == ErrorHandling.None ? HandleAsPerConfiguredOptions(r.Error, options, logger) : r.Error;
            else
                return HandleAsPerConfiguredOptions(r.Error, options, logger);
        });
    }
}