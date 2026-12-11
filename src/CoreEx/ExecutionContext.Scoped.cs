namespace CoreEx;

public partial class ExecutionContext
{
    /// <summary>Executes an operation in a fresh async DI scope without disposing the caller's ambient context.</summary>
    /// <typeparam name="T">The operation's return type, including a Result returned without error conversion.</typeparam>
    /// <param name="serviceProvider">The provider from which to create an independent scope.</param>
    /// <param name="action">The awaited operation; resolve business services from the supplied context's provider.</param>
    /// <param name="configure">The optional configuration of the fresh context using the ambient parent, before business-service resolution. Explicitly select trusted identity/culture/metadata to propagate.</param>
    /// <param name="cancellationToken">The cancellation token forwarded to the operation.</param>
    /// <returns>The original operation result after asynchronous scope disposal.</returns>
    /// <remarks>No parent state is inherited automatically. Messages, attributes, and timestamps remain fresh unless explicitly configured. Do not retain scoped services or start unawaited work. Factory/configuration, operation, and disposal faults propagate; parent restoration occurs on every exit path. Existing AddExecutionContext and host ownership semantics are unchanged.</remarks>
    public static Task<T> RunScopedAsync<T>(IServiceProvider serviceProvider, Func<ExecutionContext, CancellationToken, Task<T>> action, Action<ExecutionContext?, ExecutionContext>? configure = null, CancellationToken cancellationToken = default)
        => RunScopedCoreAsync(serviceProvider, _asyncLocal.Value, action, false, configure, cancellationToken);

    /// <summary>Executes an operation in a fresh async DI scope, inheriting approved metadata from the ambient context.</summary>
    /// <typeparam name="T">The operation's return type, including a Result returned without error conversion.</typeparam>
    /// <param name="serviceProvider">The provider from which to create an independent scope.</param>
    /// <param name="action">The awaited operation; resolve business services from the supplied context's provider.</param>
    /// <param name="configure">Optional final configuration after inherited metadata is applied and before business-service resolution.</param>
    /// <param name="cancellationToken">The cancellation token forwarded to the operation.</param>
    /// <returns>The original operation result after asynchronous scope disposal.</returns>
    /// <remarks>The child remains a distinct DI-owned context; its messages, attributes, timestamp, and service provider are never inherited.</remarks>
    public static Task<T> RunScopedInheritedAsync<T>(IServiceProvider serviceProvider, Func<ExecutionContext, CancellationToken, Task<T>> action, Action<ExecutionContext?, ExecutionContext>? configure = null, CancellationToken cancellationToken = default)
        => RunScopedCoreAsync(serviceProvider, _asyncLocal.Value, action, true, configure, cancellationToken);

    /// <summary>Executes an operation in a fresh async DI scope, inheriting approved metadata from the explicitly supplied parent context.</summary>
    /// <typeparam name="T">The operation's return type, including a Result returned without error conversion.</typeparam>
    /// <param name="serviceProvider">The provider from which to create an independent scope.</param>
    /// <param name="parentContext">The trusted parent context, which may be supplied when ambient context flow is suppressed.</param>
    /// <param name="action">The awaited operation; resolve business services from the supplied context's provider.</param>
    /// <param name="configure">Optional final configuration after inherited metadata is applied and before business-service resolution.</param>
    /// <param name="cancellationToken">The cancellation token forwarded to the operation.</param>
    /// <returns>The original operation result after asynchronous scope disposal.</returns>
    /// <remarks>The child remains a distinct DI-owned context.</remarks>
    public static Task<T> RunScopedInheritedAsync<T>(IServiceProvider serviceProvider, ExecutionContext parentContext, Func<ExecutionContext, CancellationToken, Task<T>> action, Action<ExecutionContext?, ExecutionContext>? configure = null, CancellationToken cancellationToken = default)
        => RunScopedCoreAsync(serviceProvider, parentContext.ThrowIfNull(), action, true, configure, cancellationToken);

    /// <summary>Executes an operation without a return value in a fresh async DI scope while preserving the caller's ambient context.</summary>
    /// <param name="serviceProvider">The provider from which to create an independent scope.</param>
    /// <param name="action">The awaited operation; resolve business services from the supplied context's provider.</param>
    /// <param name="configure">The optional explicit parent-to-child configuration before business-service resolution.</param>
    /// <param name="cancellationToken">The cancellation token forwarded to the operation.</param>
    /// <returns>The asynchronous operation, including scope disposal and parent restoration.</returns>
    /// <remarks>Uses the same ownership and inheritance rules as the value-returning overload. Cancellation and faults are not translated into Results.</remarks>
    public static Task RunScopedAsync(IServiceProvider serviceProvider, Func<ExecutionContext, CancellationToken, Task> action, Action<ExecutionContext?, ExecutionContext>? configure = null, CancellationToken cancellationToken = default)
    {
        action.ThrowIfNull();
        return RunScopedCoreAsync(serviceProvider, _asyncLocal.Value, async (context, ct) =>
        {
            await action(context, ct).ConfigureAwait(false);
            return true;
        }, false, configure, cancellationToken);
    }

    /// <summary>Executes an operation without a return value in a fresh async DI scope, inheriting approved metadata from the ambient context.</summary>
    /// <param name="serviceProvider">The provider from which to create an independent scope.</param>
    /// <param name="action">The awaited operation; resolve business services from the supplied context's provider.</param>
    /// <param name="configure">Optional final configuration after inherited metadata is applied and before business-service resolution.</param>
    /// <param name="cancellationToken">The cancellation token forwarded to the operation.</param>
    /// <returns>The asynchronous operation, including scope disposal and parent restoration.</returns>
    public static Task RunScopedInheritedAsync(IServiceProvider serviceProvider, Func<ExecutionContext, CancellationToken, Task> action, Action<ExecutionContext?, ExecutionContext>? configure = null, CancellationToken cancellationToken = default)
    {
        action.ThrowIfNull();
        return RunScopedCoreAsync(serviceProvider, _asyncLocal.Value, async (context, ct) =>
        {
            await action(context, ct).ConfigureAwait(false);
            return true;
        }, true, configure, cancellationToken);
    }

    /// <summary>Executes an operation without a return value in a fresh async DI scope, inheriting approved metadata from the explicitly supplied parent context.</summary>
    /// <param name="serviceProvider">The provider from which to create an independent scope.</param>
    /// <param name="parentContext">The trusted parent context, which may be supplied when ambient context flow is suppressed.</param>
    /// <param name="action">The awaited operation; resolve business services from the supplied context's provider.</param>
    /// <param name="configure">Optional final configuration after inherited metadata is applied and before business-service resolution.</param>
    /// <param name="cancellationToken">The cancellation token forwarded to the operation.</param>
    /// <returns>The asynchronous operation, including scope disposal and parent restoration.</returns>
    public static Task RunScopedInheritedAsync(IServiceProvider serviceProvider, ExecutionContext parentContext, Func<ExecutionContext, CancellationToken, Task> action, Action<ExecutionContext?, ExecutionContext>? configure = null, CancellationToken cancellationToken = default)
    {
        action.ThrowIfNull();
        return RunScopedCoreAsync(serviceProvider, parentContext.ThrowIfNull(), async (context, ct) =>
        {
            await action(context, ct).ConfigureAwait(false);
            return true;
        }, true, configure, cancellationToken);
    }

    /// <summary>Executes an operation in a fresh async DI scope with an isolated, scope-owned execution context.</summary>
    private static async Task<T> RunScopedCoreAsync<T>(IServiceProvider serviceProvider, ExecutionContext? parent, Func<ExecutionContext, CancellationToken, Task<T>> action, bool inheritFromParent, Action<ExecutionContext?, ExecutionContext>? configure, CancellationToken cancellationToken)
    {
        serviceProvider.ThrowIfNull();
        action.ThrowIfNull();
        cancellationToken.ThrowIfCancellationRequested();

        var ambient = _asyncLocal.Value;
        ExecutionContext? ec = null;
        _asyncLocal.Value = null;

        try
        {
            await using var scope = serviceProvider.CreateAsyncScope();
            ec = scope.ServiceProvider.GetRequiredService<ExecutionContext>();
            _asyncLocal.Value = ec;
            if (inheritFromParent && parent is not null)
                ec.InheritFrom(parent);

            configure?.Invoke(parent, ec);
            using var correlationScope = Correlation.BeginScope(scope.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger<ExecutionContext>());

            cancellationToken.ThrowIfCancellationRequested();
            return await action(ec, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (ec is not null && !ec._disposed)
                    ec.Dispose();
            }
            finally
            {
                _asyncLocal.Value = ambient;
            }
        }
    }
}
