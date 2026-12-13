namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Provides the reply formatting options shared by automatic replies (<see cref="ReplyToSubscriberBehavior"/>) and deferred replies (the <see cref="EventData"/> <c>CreateReply</c> and <c>CreateFailedReply</c> extension methods).
/// </summary>
/// <remarks>Register a single instance as a singleton service (for example, <c>services.AddSingleton(new EventReplyOptions { ... })</c>) so both paths format replies identically: <see cref="ReplyToSubscriberBehavior"/>
/// receives it by constructor injection, and the reply factories resolve it from the current <see cref="ExecutionContext"/> where not passed explicitly;
/// <see cref="Default"/> is used where none is registered.</remarks>
public sealed class EventReplyOptions
{
    /// <summary>
    /// Gets the default <see cref="EventReplyOptions"/>.
    /// </summary>
    public static EventReplyOptions Default { get; } = new();

    /// <summary>
    /// Gets the function that creates the reply <see cref="EventData.Title"/> from the <see cref="EventReplyContext"/> and <see cref="EventReplyOutcome"/>.
    /// </summary>
    /// <remarks>Defaults to <see cref="DefaultTitleFormatter"/>. A <see langword="null"/> result defers to the <see cref="IEventFormatter"/> default title convention.</remarks>
    public Func<EventReplyContext, EventReplyOutcome, string?> TitleFormatter { get; init => field = value.ThrowIfNull(); } = DefaultTitleFormatter;

    /// <summary>
    /// Gets the function that creates the failure reply <see cref="ProblemDetails"/> (published as <see cref="EventData.Data"/> with a <see cref="MediaTypeNames.Application.ProblemJson"/> content type) from the processing exception.
    /// </summary>
    /// <remarks>Defaults to <see cref="DefaultFailureDetailsFormatter"/>. A <see langword="null"/> result publishes the failure reply without data.</remarks>
    public Func<Exception?, ProblemDetails?> FailureDetailsFormatter { get; init => field = value.ThrowIfNull(); } = DefaultFailureDetailsFormatter;

    /// <summary>
    /// Creates the default reply title: the request title suffixed with '<c>.reply.</c>' and the lowercase outcome; for example, '<c>contoso.products.product.reserve.v1.reply.succeeded</c>'.
    /// </summary>
    /// <param name="context">The <see cref="EventReplyContext"/>.</param>
    /// <param name="outcome">The <see cref="EventReplyOutcome"/>.</param>
    /// <returns>The reply title; or <see langword="null"/> where the request has no title.</returns>
    public static string? DefaultTitleFormatter(EventReplyContext context, EventReplyOutcome outcome)
        => string.IsNullOrWhiteSpace(context.ThrowIfNull().RequestTitle) ? null : $"{context.RequestTitle}.reply.{outcome.ToString().ToLowerInvariant()}";

    /// <summary>
    /// Creates the default failure reply <see cref="ProblemDetails"/> from the first <see cref="IExtendedException"/> within the processing exception or its inner exceptions.
    /// </summary>
    /// <param name="error">The processing exception; <see langword="null"/> where unknown.</param>
    /// <returns>The <see cref="ProblemDetails"/>.</returns>
    /// <remarks>Mirrors the CoreEx HTTP problem details without the HTTP-specific members: the <see cref="ProblemDetails.Title"/>, <see cref="ProblemDetails.Detail"/>, <see cref="ProblemDetails.Status"/>, <see cref="ProblemDetails.ErrorType"/>,
    /// <see cref="ProblemDetails.ErrorCode"/> and <see cref="IExtendedException.Extensions"/>; plus, for a <see cref="ValidationException"/>, the error messages grouped by property within the <see cref="ProblemDetails.ErrorsKey"/> extension.
    /// <para>Any other exception, or an <see cref="IExtendedException"/> that is not <see cref="IExtendedException.IsError"/> (an unexpected failure), results in the generic <see cref="UnexpectedInternalException"/> message only, so internal diagnostics are never exposed.</para></remarks>
    public static ProblemDetails DefaultFailureDetailsFormatter(Exception? error)
    {
        var extended = GetExtendedException(error);
        if (extended is null || !extended.IsError)
            return new ProblemDetails { Title = new UnexpectedInternalException().Message, Status = (int)System.Net.HttpStatusCode.InternalServerError };

        var details = new ProblemDetails
        {
            Title = extended.Message,
            Detail = extended.Detail,
            Status = (int)extended.StatusCode,
            ErrorType = extended.ErrorType,
            ErrorCode = extended.ErrorCode
        };

        if (extended is ValidationException { Messages.Count: > 0 } vex)
        {
            var errors = vex.Messages.GetMessagesForType(CoreEx.Entities.MessageType.Error)
                .Where(x => x.Property is not null && x.Text is not null)
                .GroupBy(x => x.Property!)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Text!.ToString()!).ToArray());

            if (errors.Count > 0)
                details.Extensions![ProblemDetails.ErrorsKey] = errors;
        }

        if (extended.HasExtensions)
        {
            foreach (var kvp in extended.Extensions)
            {
                details.Extensions!.TryAdd(kvp.Key, kvp.Value);
            }
        }

        return details;
    }

    /// <summary>
    /// Gets the error code where the first <see cref="IExtendedException"/> within the processing exception or its inner exceptions is a known (<see cref="IExtendedException.IsError"/>) error.
    /// </summary>
    /// <remarks>An unexpected extended exception stops the search so that no diagnostic error code from it, or its inner exceptions, is exposed.</remarks>
    internal static string? GetErrorCode(Exception? error) => GetExtendedException(error) is { IsError: true, ErrorCode: { Length: > 0 } code } ? code : null;

    /// <summary>
    /// Resolves the options to use: the specified options; otherwise, those registered within the current <see cref="ExecutionContext"/>; otherwise, <see cref="Default"/>.
    /// </summary>
    internal static EventReplyOptions Resolve(EventReplyOptions? options) => options ?? ExecutionContext.GetService<EventReplyOptions>() ?? Default;

    /// <summary>
    /// Gets the first <see cref="IExtendedException"/> from the processing exception or its inner exceptions.
    /// </summary>
    private static IExtendedException? GetExtendedException(Exception? error)
    {
        while (error is not null)
        {
            if (error is IExtendedException extended)
                return extended;

            error = error.InnerException;
        }

        return null;
    }
}
