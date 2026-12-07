namespace CoreEx.AspNetCore.Operations;

/// <summary>
/// Configures the domain's generic asynchronous operations resource.
/// </summary>
public sealed class OperationsOptions
{
    private readonly Dictionary<string, OperationTypeDefinition> _types = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets the route prefix relative to the application.
    /// </summary>
    public string RoutePrefix { get; set; } = "/operations";

    /// <summary>
    /// Gets or sets the host-wide maximum for an opted-in operation's <c>Prefer: wait</c> request.
    /// </summary>
    /// <remarks>Defaults to ten seconds. Zero disables waiting for every operation type; enabling an individual operation still requires <see cref="OperationTypeOptions{TMessage}.WithPreferWait"/>.</remarks>
    public TimeSpan MaxWait { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Adds an operation type to the registry.
    /// </summary>
    /// <typeparam name="TMessage">The initiating message type.</typeparam>
    /// <param name="operationName">The stable application-owned operation name, independent of the CLR type name.</param>
    /// <param name="configure">The optional type-specific configuration.</param>
    public void AddOperation<TMessage>(string operationName, Action<OperationTypeOptions<TMessage>>? configure = null)
    {
        operationName.ThrowIfNullOrWhiteSpace();
        if (_types.ContainsKey(operationName))
            throw new InvalidOperationException($"Operation '{operationName}' is already registered.");

        var options = new OperationTypeOptions<TMessage>();
        configure?.Invoke(options);
        _types.Add(operationName, new OperationTypeDefinition(operationName, typeof(TMessage), options.CancellationEnabled, options.AuthorizeAsync, options.MapError, options.RetryAfter, options.WaitSettings, options.AnonymousAllowed));
    }

    /// <summary>
    /// Gets the registered operation types.
    /// </summary>
    internal IReadOnlyDictionary<string, OperationTypeDefinition> Types => _types;

    /// <summary>
    /// Validates the operation resource configuration.
    /// </summary>
    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(RoutePrefix) || !RoutePrefix.StartsWith('/') || RoutePrefix.StartsWith("//", StringComparison.Ordinal) || RoutePrefix.Contains('?') || RoutePrefix.Contains('#'))
            throw new InvalidOperationException("The operations route prefix must be an app-relative absolute path.");

        ValidateWaitDuration(MaxWait, nameof(MaxWait), allowZero: true);
    }

    /// <summary>
    /// Validates a duration supported by the wait timer.
    /// </summary>
    internal static void ValidateWaitDuration(TimeSpan value, string name, bool allowZero)
    {
        if (value < TimeSpan.Zero || (value == TimeSpan.Zero && !allowZero) || (value > TimeSpan.Zero && value < TimeSpan.FromMilliseconds(1)) || value.TotalMilliseconds > uint.MaxValue - 1d)
            throw new ArgumentOutOfRangeException(name, "The wait duration must be at least one millisecond and within the supported timer range, or zero when disabling waits.");
    }

    /// <summary>
    /// Resolves an explicitly named operation, or the sole registration for the published message type.
    /// </summary>
    internal OperationTypeDefinition Resolve(Type messageType, string? operationName)
    {
        if (operationName is not null)
        {
            if (_types.TryGetValue(operationName, out var named) && named.MessageType == messageType)
                return named;
        }
        else
        {
            var matches = _types.Values.Where(d => d.MessageType == messageType).Take(2).ToArray();
            if (matches.Length == 1)
                return matches[0];
        }

        throw new InvalidOperationException($"Tracked publishing requires an unambiguous registered operation name for message type '{messageType.FullName}'.");
    }

    /// <summary>
    /// Indicates whether any registered operation type allows anonymous ownership.
    /// </summary>
    internal bool AnyAnonymousAllowed => _types.Values.Any(t => t.AnonymousAllowed);

    /// <summary>
    /// Determines whether the execution user is an authenticated caller that can own and observe an operation.
    /// </summary>
    internal static bool HasOwner(ExecutionContext context)
        => !ReferenceEquals(context.User, AuthenticationUser.EnvironmentUser)
            && context.User.Type is AuthenticationType.ApplicationUser or AuthenticationType.AccountUser or AuthenticationType.SystemUser
            && !string.IsNullOrWhiteSpace(context.User.UserName);

    /// <summary>
    /// Determines whether the execution user is an unauthenticated caller with a usable username.
    /// </summary>
    internal static bool IsAnonymous(ExecutionContext context)
        => context.User.Type == AuthenticationType.Unauthenticated && !string.IsNullOrWhiteSpace(context.User.UserName);

    /// <summary>
    /// Determines whether the execution user can own and observe an operation of the specified type.
    /// </summary>
    internal static bool CanOwn(ExecutionContext context, OperationTypeDefinition definition)
        => HasOwner(context) || (definition.AnonymousAllowed && IsAnonymous(context));

    /// <summary>
    /// Enforces scope, username ownership and any additional registered authorization policy.
    /// </summary>
    internal static async Task<bool> IsAuthorizedAsync(IServiceProvider services, ExecutionContext context, OperationState state, OperationTypeDefinition definition, CancellationToken cancellationToken)
    {
        if (!CanOwn(context, definition) || string.IsNullOrWhiteSpace(state.InitiatedBy)
            || !string.Equals(state.InitiatedBy, context.User.UserName, StringComparison.Ordinal)
            || !string.Equals(state.DomainName, services.GetRequiredService<IHostSettings>().DomainName, StringComparison.Ordinal)
            || !string.Equals(state.TenantId, string.IsNullOrEmpty(context.TenantId) ? null : context.TenantId, StringComparison.Ordinal)
            || !string.Equals(state.OperationName, definition.OperationName, StringComparison.Ordinal))
            return false;

        return definition.AuthorizeAsync is null || await definition.AuthorizeAsync(context, state, cancellationToken).ConfigureAwait(false);
    }
}
