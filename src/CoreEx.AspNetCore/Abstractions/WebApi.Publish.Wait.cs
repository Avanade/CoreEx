namespace CoreEx.AspNetCore.Abstractions;

public abstract partial class WebApi<TResult>
{
    /// <summary>
    /// Honors an opted-in wait only after acceptance can be observed independently.
    /// </summary>
    private async Task<WebApiResult<TResult>> WaitOrAcceptOperationAsync(HttpRequest request, IServiceProvider services, OperationsOptions options, OperationTypeDefinition definition, IOperationStore store,
        IUnitOfWork? unitOfWork, OperationCreateResult created, long started, CancellationToken cancellationToken)
    {
        var settings = definition.WaitSettings;
        if (settings is null || options.MaxWait == TimeSpan.Zero)
            return AcceptedOperation(request, options, created.State, definition);

        var response = request.HttpContext.Response;
        var vary = response.Headers.GetCommaSeparatedValues(HeaderNames.Vary);
        if (!vary.Any(v => v == "*" || StringComparer.OrdinalIgnoreCase.Equals(v, "Prefer")))
            response.Headers.AppendCommaSeparatedValues(HeaderNames.Vary, "Prefer");

        response.Headers.CacheControl = "private, no-store";
        if (!TryGetWaitPreference(request.Headers["Prefer"], out var requested) || (!created.Created && !created.State.IsFinished))
            return AcceptedOperation(request, options, created.State, definition);

        var budget = TimeSpan.FromTicks(Math.Min(requested.Ticks, Math.Min(options.MaxWait.Ticks, settings.MaxWait.Ticks)));
        var remaining = budget - TimeProvider.System.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero)
            return AcceptedOperation(request, options, created.State, definition);

        using var requestCancellation = request.HttpContext.RequestAborted.CanBeCanceled && request.HttpContext.RequestAborted != cancellationToken
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, request.HttpContext.RequestAborted) : null;

        cancellationToken = requestCancellation?.Token ?? cancellationToken;
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            if (store is not ITransactionState { IsInTransaction: false }
                || unitOfWork is not null && unitOfWork is not ITransactionState { IsInTransaction: false })
                return AcceptedOperation(request, options, created.State, definition);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            return WaitTrackingUnavailable(request, services, options, created.State, exception);
        }

        cancellationToken.ThrowIfCancellationRequested();
        remaining = budget - TimeProvider.System.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero)
            return AcceptedOperation(request, options, created.State, definition);

        response.Headers["Operation-Location"] = GetLocationUri(request, Microsoft.AspNetCore.Builder.CoreExAspNetCoreExtensions.GetOperationPath(options, created.State.OperationId.ToString("D"))).ToString();
        response.Headers["Preference-Applied"] = "wait";
        if (created.State.IsFinished)
        {
            try
            {
                return CompletedOperation(request, created.State);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                return WaitTrackingUnavailable(request, services, options, created.State, exception);
            }
        }

        using var deadline = new CancellationTokenSource(remaining, TimeProvider.System);
        using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        var waitToken = waitCancellation.Token;
        var state = created.State;
        var delay = settings.InitialPollDelay;

        try
        {
            while (true)
            {
                waitToken.ThrowIfCancellationRequested();
                if (TimeProvider.System.GetElapsedTime(started) >= budget)
                    return AcceptedOperation(request, options, state, definition);

                OperationState? current;
                try
                {
                    current = await store.GetByIdAsync(state.OperationId, waitToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (waitToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    return WaitTrackingUnavailable(request, services, options, state, exception);
                }

                waitToken.ThrowIfCancellationRequested();
                if (current is null || current.OperationId != state.OperationId)
                    return WaitTrackingUnavailable(request, services, options, state, new InvalidOperationException("The accepted operation disappeared or returned a different identifier during polling."));

                bool authorized;
                try
                {
                    authorized = await OperationsOptions.IsAuthorizedAsync(services, ExecutionContext, current, definition, waitToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (waitToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    return WaitTrackingUnavailable(request, services, options, state, exception);
                }

                if (!authorized)
                {
                    response.Headers.Remove("Operation-Location");
                    response.Headers.Remove("Preference-Applied");
                    return new WebApiResult<TResult>(response) { Exception = new NotFoundException() };
                }

                waitToken.ThrowIfCancellationRequested();
                state = current;
                if (state.IsFinished)
                {
                    try
                    {
                        return CompletedOperation(request, state);
                    }
                    catch (Exception exception) when (!waitToken.IsCancellationRequested)
                    {
                        return WaitTrackingUnavailable(request, services, options, state, exception);
                    }
                }

                remaining = budget - TimeProvider.System.GetElapsedTime(started);
                if (remaining <= TimeSpan.Zero)
                    return AcceptedOperation(request, options, state, definition);

                // Let the deadline end the wait rather than shorten the final poll delay to a potentially immediate one.
                await Task.Delay(delay < remaining ? delay : Timeout.InfiniteTimeSpan, TimeProvider.System, waitToken).ConfigureAwait(false);
                delay = TimeSpan.FromTicks(Math.Min(settings.MaxPollDelay.Ticks, delay.Ticks * 2));
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return AcceptedOperation(request, options, state, definition);
        }
    }

    /// <summary>
    /// Creates the final response for an authorized terminal operation.
    /// </summary>
    private WebApiResult<TResult> CompletedOperation(HttpRequest request, OperationState state)
    {
        var response = request.HttpContext.Response;
        if (state.Status == CoreEx.Operations.OperationStatus.Succeeded)
        {
            if (state.ResultLocation is not null)
            {
                response.Headers.Location = GetLocationUri(request, new Uri(state.ResultLocation, UriKind.RelativeOrAbsolute)).ToString();
                return new WebApiResult<TResult>(response) { StatusCode = HttpStatusCode.SeeOther };
            }

            if (state.ResultData is null)
                return new WebApiResult<TResult>(response) { StatusCode = HttpStatusCode.NoContent };

            using var document = JsonDocument.Parse(state.ResultData);
            return CreateContentForValue(new WebApiOptions(request) { WebApi = this }.WithStatusCode(HttpStatusCode.OK), document.RootElement.Clone());
        }

        var (code, message) = state.Status switch
        {
            CoreEx.Operations.OperationStatus.Failed => ("operation-failed", "The operation failed."),
            CoreEx.Operations.OperationStatus.Cancelled => ("operation-canceled", "The operation was canceled."),
            CoreEx.Operations.OperationStatus.Expired => ("operation-expired", "The operation expired without a confirmed outcome."),
            _ => throw new InvalidOperationException($"Unexpected terminal operation status '{state.Status}'.")
        };

        return new WebApiResult<TResult>(response) { Exception = new ConflictException(message).WithErrorCode(code) };
    }

    /// <summary>
    /// Reports an observation failure without suggesting that the accepted command should be sent again.
    /// </summary>
    private WebApiResult<TResult> WaitTrackingUnavailable(HttpRequest request, IServiceProvider services, OperationsOptions options, OperationState state, Exception exception)
    {
        var response = request.HttpContext.Response;
        response.Headers["Operation-Location"] = GetLocationUri(request, Microsoft.AspNetCore.Builder.CoreExAspNetCoreExtensions.GetOperationPath(options, state.OperationId.ToString("D"))).ToString();
        var error = Microsoft.AspNetCore.Builder.CoreExAspNetCoreExtensions.TrackingUnavailable(services, exception, "Observing an accepted operation failed.", "Operation tracking is temporarily unavailable. Check the operation location before retrying.");
        error.RetryAfter = null;
        return new WebApiResult<TResult>(response) { Exception = error, BypassExceptionLogging = true };
    }

    /// <summary>
    /// Finds the first wait preference, respecting quoted commas and repeated header values.
    /// </summary>
    private static bool TryGetWaitPreference(StringValues headers, out TimeSpan requested)
    {
        requested = TimeSpan.Zero;
        foreach (var header in headers)
        {
            if (string.IsNullOrEmpty(header))
                continue;

            var start = 0;
            var quoted = false;
            var escaped = false;
            for (var i = 0; i <= header.Length; i++)
            {
                if (i < header.Length)
                {
                    var character = header[i];
                    if (escaped)
                    {
                        escaped = false;
                        continue;
                    }

                    if (quoted && character == '\\')
                    {
                        escaped = true;
                        continue;
                    }

                    if (character == '"')
                        quoted = !quoted;

                    if (character != ',' || quoted)
                        continue;
                }

                if (TryParseWaitPreference(header.AsSpan(start, i - start).Trim(), out requested))
                    return requested > TimeSpan.Zero;

                start = i + 1;
            }
        }

        return false;
    }

    /// <summary>
    /// Recognizes one wait token, returning zero for its malformed or zero value.
    /// </summary>
    private static bool TryParseWaitPreference(ReadOnlySpan<char> preference, out TimeSpan requested)
    {
        requested = TimeSpan.Zero;
        var end = preference.IndexOfAny("=; \t");
        var name = end < 0 ? preference : preference[..end];
        if (!name.Equals("wait", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!System.Net.Http.Headers.NameValueWithParametersHeaderValue.TryParse(preference.ToString(), out var parsed) || parsed.Value is null)
            return true;

        var value = parsed.Value.AsSpan();
        foreach (var character in value)
        {
            if (character is < '0' or > '9')
                return true;
        }

        value = value.TrimStart('0');
        if (value.IsEmpty)
            return true;

        var seconds = uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedSeconds) ? parsedSeconds : uint.MaxValue;
        requested = TimeSpan.FromSeconds(seconds);
        return true;
    }
}
