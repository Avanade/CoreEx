namespace CoreEx.RefData;

/// <summary>
/// Provides the centralized reference data orchestration. Primarily responsible for the management of one or more <see cref="IReferenceDataProvider"/> instances.  
/// </summary>
/// <remarks>Provides <i>cached</i> access to the underlying reference data collections via the likes of <see cref="GetByTypeAsync{TRef}"/>, <see cref="GetByTypeAsync(Type, CancellationToken)"/> or <see cref="GetByNameAsync(string, CancellationToken)"/>.
/// <para>To improve performance the reference data <i>should</i> be cached; this is enabled using the <see cref="IReferenceDataCache"/>. On a cache miss, the underlying provider load runs in a worker task and a fresh DI scope managed by <see cref="ExecutionContext"/>, isolating scoped services and preventing the caller's ambient transaction from flowing into the load.</para></remarks>
/// <param name="serviceProvider">The <see cref="IServiceProvider"/> needed to instantiate the registered providers, etc.</param>
/// <param name="logger">The <see cref="ILogger"/>.</param>
public sealed class ReferenceDataOrchestrator(IServiceProvider serviceProvider, ILogger<ReferenceDataOrchestrator> logger)
{
    private const string InvokerCacheType = "refdata.cachetype";
    private const string InvokerCacheState = "refdata.cachestate";
    private const string InvokerCacheCount = "refdata.cachecount";

    private static readonly AsyncLocal<ReferenceDataOrchestrator?> _asyncLocal = new();
    private readonly ReferenceDataOrchestratorInvoker _invoker = serviceProvider?.GetService<ReferenceDataOrchestratorInvoker>() ?? new();

#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private readonly ConcurrentDictionary<Type, Type> _typeToProvider = new();
    private readonly ConcurrentDictionary<string, Type> _nameToType = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Type, Type> _typeToCollType = new();
    private readonly ConcurrentDictionary<string, Type> _nameMappings = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Type, string> _typeToName = new();
    private IReferenceDataQuery? _referenceDataQuery;

    /// <summary>
    /// Tries to get the current <see cref="ReferenceDataOrchestrator"/> for the executing thread graph (see <see cref="AsyncLocal{T}"/>), or if not set, the <see cref="ExecutionContext"/> <see cref="IServiceProvider"/> service is used.
    /// </summary>
    /// <param name="referenceDataOrchestrator">The <see cref="Current"/> <see cref="ReferenceDataOrchestrator"/> where <see cref="HasCurrent"/>; otherwise, <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when <see cref="HasCurrent"/>; otherwise, <see langword="false"/>.</returns>
    public static bool TryGetCurrent([NotNullWhen(true)] out ReferenceDataOrchestrator? referenceDataOrchestrator)
    {
        referenceDataOrchestrator = _asyncLocal.Value ??= ExecutionContext.GetService<ReferenceDataOrchestrator>();
        return referenceDataOrchestrator is not null;
    }

    /// <summary>
    /// Gets the current <see cref="ReferenceDataOrchestrator"/> for the executing thread graph (see <see cref="AsyncLocal{T}"/>), or if not set, the <see cref="ExecutionContext"/> <see cref="IServiceProvider"/> service is used.
    /// </summary>
    public static ReferenceDataOrchestrator Current => TryGetCurrent(out var rdo) ? rdo : throw new InvalidOperationException($"Unable to get an instance of the {nameof(ReferenceDataOrchestrator)} from the {nameof(ExecutionContext)}; the {nameof(ReferenceDataOrchestrator)} must be registered as a singleton service");

    /// <summary>
    /// Indicates whether the <see cref="ReferenceDataOrchestrator"/> <see cref="Current"/> has a value.
    /// </summary>
    public static bool HasCurrent => TryGetCurrent(out var _);

    /// <summary>
    /// Sets (or overrides) the <see cref="Current"/> instance.
    /// </summary>
    /// <param name="orchestrator">The <see cref="ReferenceDataOrchestrator"/>.</param>
    public static void SetCurrent(ReferenceDataOrchestrator? orchestrator = null) => _asyncLocal.Value = orchestrator;

    /// <summary>
    /// Gets the <see cref="IServiceProvider"/>.
    /// </summary>
    public IServiceProvider ServiceProvider { get; } = serviceProvider.ThrowIfNull();

    /// <summary>
    /// Gets the <see cref="ILogger"/>.
    /// </summary>
    public ILogger Logger { get; } = logger.ThrowIfNull();

    /// <summary>
    /// Gets or sets the <see cref="ParallelOptions.MaxDegreeOfParallelism"/> to use when performing a reference-data prefetch.
    /// </summary>
    /// <remarks>Defaults to <c>2</c> to minimize potential impact</remarks>
    public int PrefetchMaxDegreeOfParallelism { get; set; } = 2;

    /// <summary>
    /// Registers the <see cref="IReferenceDataProvider"/> <see cref="Type"/>.
    /// </summary>
    /// <returns>The <see cref="ReferenceDataOrchestrator"/> to support fluent-style method-chaining.</returns>
    /// <remarks>Internally this builds the relationship between the <see cref="IReferenceDataProvider.Types"/> and the owning <see cref="IReferenceDataProvider"/> to enable cached access to the underlying 
    /// <see cref="IReferenceDataCollection"/> using <see cref="GetByTypeAsync(Type, CancellationToken)"/> or <see cref="this[Type]"/>.</remarks>
    public ReferenceDataOrchestrator Register() => Register<IReferenceDataProvider>();

    /// <summary>
    /// Registers an <see cref="IReferenceDataProvider"/> <see cref="Type"/>.
    /// </summary>
    /// <typeparam name="TProvider">The <see cref="IReferenceDataProvider"/> to register.</typeparam>
    /// <returns>The <see cref="ReferenceDataOrchestrator"/> to support fluent-style method-chaining.</returns>
    /// <remarks>Internally this builds the relationship between the <see cref="IReferenceDataProvider.Types"/> and the owning <see cref="IReferenceDataProvider"/> to enable cached access to the underlying 
    /// <see cref="IReferenceDataCollection"/> using <see cref="GetByTypeAsync(Type, CancellationToken)"/> or <see cref="this[Type]"/>.</remarks>
    public ReferenceDataOrchestrator Register<TProvider>() where TProvider : IReferenceDataProvider
    {
        using var scope = ServiceProvider.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<TProvider>();

        // Lock to ensure that the two internal dictionaries (together) are updated in a thread-safe manner
        lock (_lock)
        {
            // Wire up the primary provider types.
            var types = provider.Types;
            foreach (var (refType, collType) in types)
            {
                if (_nameToType.ContainsKey(refType.Name))
                    throw new InvalidOperationException($"Type '{refType.FullName}' cannot be added as name '{refType.Name}' already associated with previously added Type '{_nameToType.GetValueOrDefault(refType.Name)?.FullName}'.");

                if (!_typeToProvider.TryAdd(refType, typeof(TProvider)))
                    throw new InvalidOperationException($"Type '{refType.FullName}' cannot be added as already associated with previously added Provider '{_typeToProvider.GetValueOrDefault(refType)?.GetType().FullName}'.");

                _nameToType.TryAdd(refType.Name, refType);
                _typeToCollType.TryAdd(refType, collType);
            }

            // Wire up the specified alternate names.
            if (provider.AlternateNames is not null)
            {
                var duplicateType = provider.AlternateNames.GroupBy(x => x.Item2).FirstOrDefault(g => g.Count() > 1);
                if (duplicateType is not null)
                    throw new InvalidOperationException($"Type '{duplicateType.Key.FullName}' cannot be added as it has more than one alternate name registered by provider '{typeof(TProvider).FullName}'.");

                foreach (var (altName, altType) in provider.AlternateNames)
                {
                    var primary = _nameToType.GetValueOrDefault(altName);
                    if (primary is not null)
                    {
                        if (altType != primary)
                            throw new InvalidOperationException($"Alternate name '{altName}' cannot be added as already associated with previously added Type '{primary?.FullName}'.");

                        continue;
                    }

                    if (!types.Any(x => x.Item1 == altType))
                        throw new InvalidOperationException($"Alternate name '{altName}' cannot be added as the referenced name '{altType}' does not exist.");

                    _nameToType.TryAdd(altName, altType);
                    _nameMappings.TryAdd(altName, altType);
                    _typeToName.TryAdd(altType, altName);
                }
            }

            // Wire up the name mappings for the primary names (where no alternate name exists).
            foreach (var (refType, _) in types)
            {
                if (provider.AlternateNames is not null && provider.AlternateNames.Any(x => x.Item2 == refType))
                    continue;

                _nameMappings.TryAdd(refType.Name, refType);
                _typeToName.TryAdd(refType, refType.Name);
            }
        }

        return this;
    }

    /// <summary>
    /// Determines whether the <see cref="ReferenceDataOrchestrator"/> contains the specified <see cref="IReferenceData"/> <see cref="Type"/>.
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <returns><see langword="true"/> indicates that it exists; otherwise, <see langword="false"/>.</returns>
    public bool ContainsType<TRef>() where TRef : IReferenceData => ContainsType(typeof(TRef));

    /// <summary>
    /// Determines whether the <see cref="ReferenceDataOrchestrator"/> contains the specified <see cref="IReferenceData"/> <see cref="Type"/>.
    /// </summary>
    /// <param name="type">The <see cref="IReferenceData"/> <see cref="Type"/>.</param>
    /// <returns><see langword="true"/> indicates that it exists; otherwise, <see langword="false"/>.</returns>
    public bool ContainsType(Type type) => _typeToProvider.ContainsKey(type);

    /// <summary>
    /// Determines whether the <see cref="ReferenceDataOrchestrator"/> contains the specified <see cref="IReferenceData"/> name (see <see cref="IReferenceData"/> <see cref="Type"/> <see cref="System.Reflection.MemberInfo.Name"/>). 
    /// </summary>
    /// <param name="name">The reference data name.</param>
    /// <returns><see langword="true"/> indicates that it exists; otherwise, <see langword="false"/>.</returns>
    public bool ContainsName(string name) => _nameToType.ContainsKey(name);

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/> synchronously. 
    /// </summary>
    /// <param name="type">The <see cref="IReferenceData"/> <see cref="Type"/>.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, <see langword="null"/>.</returns>
    public IReferenceDataCollection? this[Type type] => GetByType(type);

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> name (see <see cref="IReferenceData"/> <see cref="Type"/> <see cref="System.Reflection.MemberInfo.Name"/>) synchronously. 
    /// </summary>
    /// <param name="name">The reference data name.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, <see langword="null"/>.</returns>
    public IReferenceDataCollection? this[string name] => GetByName(name);

    /// <summary>
    /// Gets a <see cref="Type"/> list for all the registered <see cref="IReferenceData"/> types.
    /// </summary>
    /// <returns>The <see cref="Type"/> list.</returns>
    public IEnumerable<Type> GetAllTypes() => _typeToProvider.Keys;

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/>. 
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, <see langword="null"/>.</returns>
    public IReferenceDataCollection? GetByType<TRef>() where TRef : IReferenceData => GetByType(typeof(TRef));

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/>. 
    /// </summary>
    /// <param name="type">The <see cref="IReferenceData"/> <see cref="Type"/>.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, <see langword="null"/>.</returns>
    public IReferenceDataCollection? GetByType(Type type)
    {
        // To ensure greatest flexibility of the reference data capabilities, it may (and often from class properties by-design), be called in contexts where an async execution context is not available,
        // so we need to support a synchronous call pattern which will execute the underlying async code as it will need to get from cache or underlying repository. RunSync is also optimized to avoid
        // unnecessary context switches where the underlying code is already completed.
        return Invoker.RunSync(() => GetByTypeAsync(type));
    }

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/> (will throw <see cref="InvalidOperationException"/> where not found).
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, will throw an <see cref="InvalidOperationException"/>.</returns>
    public IReferenceDataCollection GetByTypeRequired<TRef>() where TRef : IReferenceData => GetByTypeRequired(typeof(TRef));

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/> (will throw <see cref="InvalidOperationException"/> where not found).
    /// </summary>
    /// <param name="type">The <see cref="IReferenceData"/> <see cref="Type"/>.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, will throw an <see cref="InvalidOperationException"/>.</returns>
    public IReferenceDataCollection GetByTypeRequired(Type type) => Invoker.RunSync(() => GetByTypeRequiredAsync(type));

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/>. 
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, <see langword="null"/>.</returns>
    public Task<IReferenceDataCollection?> GetByTypeAsync<TRef>(CancellationToken cancellationToken = default) where TRef : IReferenceData => GetByTypeAsync(typeof(TRef), cancellationToken);

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/>. 
    /// </summary>
    /// <param name="type">The <see cref="IReferenceData"/> <see cref="Type"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, <see langword="null"/>.</returns>
    public async Task<IReferenceDataCollection?> GetByTypeAsync(Type type, CancellationToken cancellationToken = default)
    {
        if (!_typeToProvider.TryGetValue(type.ThrowIfNull(), out var providerType))
            return null;

        if (!ExecutionContext.HasCurrent)
            throw new InvalidOperationException($"The {nameof(ReferenceDataOrchestrator)} requires an active {nameof(ExecutionContext)} to support underlying scoped service resolution.");

        // Get the underlying scoped cache.
        var cache = ExecutionContext.GetRequiredService<IReferenceDataCache>();

        // Get the corresponding reference data collection type.
        var collType = _typeToCollType[type];

        // Get or create the reference data collection.
        var coll = await cache.GetOrCreateAsync(collType, (collType, cancellationToken) =>
        {
            return _invoker.InvokeAsync(this, async (tracer, cancellationToken) =>
            {
                if (tracer.Activity is not null)
                {
                    tracer.Activity.AddTag(InvokerCacheType, type.ToString());
                    tracer.Activity.AddTag(InvokerCacheState, "Task.Run");
                }

                if (Logger?.IsEnabled(LogLevel.Debug) == true)
                    Logger.LogDebug("Reference data type {RefDataType} cache load start: ExecutionContext.RunScopedAsync and Threading.ExecutionContext.SuppressFlow to support underlying cache data get.", type.FullName);

                /* 
                 * OK, a bit of complexity going on here. Why? As we do not know exactly when this method will be called, we need to:
                 * a) ensure that the underlying reference data provider is executed in a completely separate execution context to the caller to ensure that any scoped services used by the provider do not 
                 *    impact the caller's execution context and/or scoped services.
                 * b) when called, are we are retrieving data from a repository, and the caller in a transaction scope, we do not want to flow the transaction scope to the new thread as this may cause deadlocks;
                 *    achieved by using Threading.ExecutionContext.SuppressFlow.
                 * c) a Task.Run is used to ensure that the provider execution occurs on a different thread to the caller, again to ensure complete execution context separation. Note that the Task.Run is executed
                 *    within the context of the cache GetOrCreateAsync factory method, so will only be used when the cache item is not already populated.
                 */

                using var parent = ExecutionContext.Current.CreateCopy();
                var rdo = this;

                Task<IReferenceDataCollection> task;
                using (System.Threading.ExecutionContext.SuppressFlow())
                {
                    task = Task.Run(async () =>
                    {
                        try
                        {
                            return await ExecutionContext.RunScopedInheritedAsync(ServiceProvider, parent, (_, ct) => GetByTypeInNewScopeAsync(rdo, type, providerType, ct), cancellationToken: cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (!(ex.IsCanceled() && cancellationToken.IsCancellationRequested) && Logger?.IsEnabled(LogLevel.Error) == true)
                        {
                            Logger.LogError(ex, "Reference data type {RefDataType} cache load failed in worker task: {ex.Message}", type.FullName, ex.Message);
                            throw; // Re-throw to propagate
                        }
                    });
                }

                var coll = await task.WaitAsync(cancellationToken).ConfigureAwait(false);

                if (Logger?.IsEnabled(LogLevel.Information) == true)
                    Logger.LogInformation("Reference data type {RefDataType} cache load finish: {ItemCount} items cached.", type.ToString(), coll.Count);

                tracer.Activity?.AddTag(InvokerCacheCount, coll.Count);

                return coll;
            }, cancellationToken, nameof(GetByTypeAsync));
        }, cancellationToken).ConfigureAwait(false);

        return coll ?? throw new InvalidOperationException($"The {nameof(IReferenceDataCollection)} returned for Type '{type.FullName}' from Provider '{providerType.FullName}' must not be null.");
    }

    /// <summary>
    /// Performs the actual reference data load in a new thread context / scope.
    /// </summary>
    private async Task<IReferenceDataCollection> GetByTypeInNewScopeAsync(ReferenceDataOrchestrator rdo, Type type, Type providerType, CancellationToken cancellationToken)
    {
        var parent = _asyncLocal.Value;
        _asyncLocal.Value = rdo;

        try
        {
            // Start related activity as this "work" is occurring on an unrelated different thread (by design to ensure complete execution separation).
            return await _invoker.InvokeAsync(rdo, async (tracer, cancellationToken) =>
            {
                if (tracer.Activity is not null)
                {
                    tracer.Activity.AddTag(InvokerCacheType, type.ToString());
                    tracer.Activity.AddTag(InvokerCacheState, "Task.Worker");
                }

                var provider = (IReferenceDataProvider)ExecutionContext.GetRequiredService(providerType);
                var coll = await provider.GetAsync(type, cancellationToken).ConfigureAwait(false);

                tracer.Activity?.AddTag(InvokerCacheCount, coll.Count);

                return coll;
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _asyncLocal.Value = parent;
        }
    }

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/> (will throw <see cref="InvalidOperationException"/> where not found).
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, will throw an <see cref="InvalidOperationException"/>.</returns>
    public Task<IReferenceDataCollection> GetByTypeRequiredAsync<TRef>(CancellationToken cancellationToken = default) where TRef : IReferenceData
        => GetByTypeRequiredAsync(typeof(TRef), cancellationToken);

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/> (will throw <see cref="InvalidOperationException"/> where not found).
    /// </summary>
    /// <param name="type">The <see cref="IReferenceData"/> <see cref="Type"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, will throw an <see cref="InvalidOperationException"/>.</returns>
    public async Task<IReferenceDataCollection> GetByTypeRequiredAsync(Type type, CancellationToken cancellationToken = default)
        => (await GetByTypeAsync(type, cancellationToken).ConfigureAwait(false)) ?? throw new InvalidOperationException($"Reference data collection for type '{type.FullName}' does not exist.");

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> name (see <see cref="IReferenceData"/> <see cref="Type"/> <see cref="System.Reflection.MemberInfo.Name"/>). 
    /// </summary>
    /// <param name="name">The reference data name.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, <see langword="null"/>.</returns>
    public IReferenceDataCollection? GetByName(string name)
        => _nameToType.TryGetValue(name.ThrowIfNull(), out var type) ? GetByType(type) : null;

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> name (see <see cref="IReferenceData"/> <see cref="Type"/> <see cref="System.Reflection.MemberInfo.Name"/>). 
    /// </summary>
    /// <param name="name">The reference data name.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, <see langword="null"/>.</returns>
    public IReferenceDataCollection GetByNameRequired(string name)
         => _nameToType.TryGetValue(name.ThrowIfNull(), out var type) ? GetByTypeRequired(type) : throw new InvalidOperationException($"Reference data collection for name '{name}' does not exist.");

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> name (see <see cref="IReferenceData"/> <see cref="Type"/> <see cref="System.Reflection.MemberInfo.Name"/>). 
    /// </summary>
    /// <param name="name">The reference data name.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, <see langword="null"/>.</returns>
    public Task<IReferenceDataCollection?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
        => _nameToType.TryGetValue(name.ThrowIfNull(), out var type) ? GetByTypeAsync(type, cancellationToken) : Task.FromResult<IReferenceDataCollection?>(null);

    /// <summary>
    /// Gets the <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> name (see <see cref="IReferenceData"/> <see cref="Type"/> <see cref="System.Reflection.MemberInfo.Name"/>). 
    /// </summary>
    /// <param name="name">The reference data name.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The corresponding <see cref="IReferenceDataCollection"/> where found; otherwise, <see langword="null"/>.</returns>
    public Task<IReferenceDataCollection> GetByNameRequiredAsync(string name, CancellationToken cancellationToken = default)
        => _nameToType.TryGetValue(name.ThrowIfNull(), out var type) ? GetByTypeRequiredAsync(type, cancellationToken) : throw new InvalidOperationException($"Reference data collection for name '{name}' does not exist.");

    /// <summary>
    /// Invalidates the cached <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/>.
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <remarks>This will result in the cached <see cref="IReferenceDataCollection"/> being removed, and then re-cached on next access.</remarks>
    public Task InvalidateAsync<TRef>(CancellationToken cancellationToken = default) where TRef : IReferenceData => InvalidateAsync(typeof(TRef), cancellationToken);

    /// <summary>
    /// Invalidates the cached <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/>.
    /// </summary>
    /// <param name="type">The <see cref="IReferenceData"/> <see cref="Type"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <remarks>This will result in the cached <see cref="IReferenceDataCollection"/> being removed, and then re-cached on next access.</remarks>
    public async Task InvalidateAsync(Type type, CancellationToken cancellationToken = default)
    {
        if (!_typeToProvider.TryGetValue(type.ThrowIfNull(), out var providerType))
            return;

        if (!ExecutionContext.HasCurrent)
            throw new InvalidOperationException($"The {nameof(ReferenceDataOrchestrator)} requires an active {nameof(ExecutionContext)} to support underlying scoped service resolution.");

        // Get the underlying scoped cache.
        var cache = ExecutionContext.GetRequiredService<IReferenceDataCache>();

        // The cache is keyed by the reference data collection type (see GetByTypeAsync), so the corresponding collection type is required for the removal.
        await cache.RemoveAsync(_typeToCollType[type], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Attempts a best-effort invalidation of the cached <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/>.
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><see langword="true"/> where the invalidation succeeded (or there was nothing to invalidate); otherwise, <see langword="false"/> where it failed.</returns>
    /// <remarks>See <see cref="TryInvalidateAsync(Type, CancellationToken)"/>.</remarks>
    public Task<bool> TryInvalidateAsync<TRef>(CancellationToken cancellationToken = default) where TRef : IReferenceData => TryInvalidateAsync(typeof(TRef), cancellationToken);

    /// <summary>
    /// Attempts a best-effort invalidation of the cached <see cref="IReferenceDataCollection"/> for the specified <see cref="IReferenceData"/> <see cref="Type"/>.
    /// </summary>
    /// <param name="type">The <see cref="IReferenceData"/> <see cref="Type"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><see langword="true"/> where the invalidation succeeded (or there was nothing to invalidate); otherwise, <see langword="false"/> where it failed.</returns>
    /// <remarks>Unlike <see cref="InvalidateAsync(Type, CancellationToken)"/>, any failure (including cancellation) is logged as a warning and swallowed; the invalidation is still awaited so that read-after-write is preserved.
    /// <para>This is intended to be invoked <i>after</i> the underlying data change has been committed, where the change is permanent and a failure to evict must not be surfaced as a failure of the operation; the cached
    /// collection will then remain stale until it expires. Do <b>not</b> invoke within the transaction as a concurrent reader could re-cache the pre-commit data.</para></remarks>
    public async Task<bool> TryInvalidateAsync(Type type, CancellationToken cancellationToken = default)
    {
        try
        {
            await InvalidateAsync(type, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Reference data type {RefDataType} cache invalidation failed; the cached collection will remain stale until it expires: {Message}", type?.FullName, ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Gets the dictionary of the single definitive external name for every registered <see cref="IReferenceData"/> <see cref="Type"/>.
    /// </summary>
    /// <returns>The dictionary of external name mappings, keyed by the external name and valued by the corresponding <see cref="IReferenceData"/> <see cref="Type"/>.</returns>
    /// <remarks>Every registered <see cref="Type"/> has exactly one entry: its declared <see cref="IReferenceDataProvider.AlternateNames"/> value where registered; otherwise its own
    /// <see cref="MemberInfo.Name"/>. This is <i>not</i> restricted to types that declare an alternate name - it covers every type known to the orchestrator, and is used both to
    /// normalize the <see cref="GetNamedAsync(IEnumerable{string}, bool, CancellationToken)"/> result keys and to name the bulk-registered reference data query roots (see
    /// <c>GraphQLLiteOptions.AddReferenceDataQueries</c> in <c>CoreEx.Data.GraphQL</c>).</remarks>
    public IReadOnlyDictionary<string, Type> GetAlternateNameMappings() => _nameMappings;

    /// <summary>
    /// Indicates whether a <see cref="IReferenceDataQuery"/> has been registered for use with the <see cref="ReferenceDataOrchestrator"/>.
    /// </summary>
    public bool HasRegisteredQuery => _referenceDataQuery is not null;

    /// <summary>
    /// Registers (overrides) the <see cref="IReferenceDataQuery"/> to use for the <see cref="ReferenceDataOrchestrator"/>.
    /// </summary>
    /// <param name="query">The <see cref="IReferenceDataQuery"/> to register.</param>
    /// <returns>The <see cref="ReferenceDataOrchestrator"/> to support fluent-style method-chaining.</returns>
    public ReferenceDataOrchestrator RegisterQuery(IReferenceDataQuery query)
    {
        _referenceDataQuery = query.ThrowIfNull();
        return this;
    }

    /// <summary>
    /// Queries for the specified <typeparamref name="TRef"/> <see cref="IReferenceData"/> type using the provided <paramref name="queryArgs"/> and <paramref name="pagingArgs"/>.
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <param name="queryArgs">The <see cref="QueryArgs"/>.</param>
    /// <param name="pagingArgs">The <see cref="PagingArgs"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="ItemsResult{TItem}"/> of <typeparamref name="TRef"/>.</returns>
    /// <remarks>Where <paramref name="pagingArgs"/> is <see langword="null"/> then <see cref="PagingArgs.None"/> will be used resulting in all regardless of any configured paging size.</remarks>
    public Task<ItemsResult<TRef>> QueryAsync<TRef>(QueryArgs? queryArgs, PagingArgs? pagingArgs, CancellationToken cancellationToken = default) where TRef : IReferenceData
    {
        if (_referenceDataQuery is null)
            throw new InvalidOperationException($"The {nameof(IReferenceDataQuery)} has not been registered; use the {nameof(RegisterQuery)} method to register.");

        return _referenceDataQuery.QueryAsync<TRef>(this, queryArgs, pagingArgs ?? PagingArgs.None, cancellationToken);
    }

    /// <summary>
    /// Queries for the specified <paramref name="refType"/> <see cref="IReferenceData"/> type using the provided <paramref name="queryArgs"/> and <paramref name="pagingArgs"/>.
    /// </summary>
    /// <param name="refType">The <see cref="IReferenceData"/> <see cref="Type"/>.</param>
    /// <param name="queryArgs">The <see cref="QueryArgs"/>.</param>
    /// <param name="pagingArgs">The <see cref="PagingArgs"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="IItemsResult"/>.</returns>
    /// <remarks>Where <paramref name="pagingArgs"/> is <see langword="null"/> then <see cref="PagingArgs.None"/> will be used resulting in all regardless of any configured paging size.</remarks>
    public Task<IItemsResult> QueryAsync(Type refType, QueryArgs? queryArgs, PagingArgs? pagingArgs, CancellationToken cancellationToken = default)
    {
        if (_referenceDataQuery is null)
            throw new InvalidOperationException($"The {nameof(IReferenceDataQuery)} has not been registered; use the {nameof(RegisterQuery)} method to register.");

        return _referenceDataQuery.QueryAsync(this, refType.ThrowIfNull(), queryArgs, pagingArgs ?? PagingArgs.None, cancellationToken);
    }

    /// <summary>
    /// Prefetches all of the named <see cref="IReferenceData"/> items.
    /// </summary>
    /// <param name="names">The list of <see cref="IReferenceData"/> names.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The actual distinct list of names used.</returns>
    /// <remarks>As the reference data is a great candidate for caching this will force a prefetch of the cache items.</remarks>
    public async Task<IEnumerable<string>> PrefetchAsync(IEnumerable<string> names, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Get the distinct list of known names to prefetch.
        var list = names.Where(ContainsName).Distinct(StringComparer.OrdinalIgnoreCase);

        // Go get 'em all!
        await Parallel.ForEachAsync(list, new ParallelOptions { MaxDegreeOfParallelism = PrefetchMaxDegreeOfParallelism, CancellationToken = cancellationToken },
            async (name, ct) => await GetByNameAsync(name, ct).ConfigureAwait(false)).ConfigureAwait(false);

        return list;
    }

    /// <summary>
    /// Prefetches all of the specified, registered <see cref="IReferenceData"/> types.
    /// </summary>
    /// <param name="types">The list of reference-data types.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The actual distinct list of types used.</returns>
    /// <remarks>Validates all types before loading any collections. Unlike name-based prefetch, unregistered types throw <see cref="InvalidOperationException"/>.
    /// Loading uses <see cref="PrefetchMaxDegreeOfParallelism"/> and the existing cache-backed, separately scoped provider execution.</remarks>
    public async Task<IEnumerable<Type>> PrefetchAsync(IEnumerable<Type> types, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Get the distinct list of known types to prefetch, validating that they are all registered.
        var list = types.ThrowIfNull().Select(type => type.ThrowIfNull()).Distinct().ToArray();
        foreach (var type in list)
        {
            if (!ContainsType(type))
                throw new InvalidOperationException($"Reference data collection for type '{type.FullName}' does not exist.");
        }

        // Go get 'em all!
        await Parallel.ForEachAsync(list, new ParallelOptions { MaxDegreeOfParallelism = PrefetchMaxDegreeOfParallelism, CancellationToken = cancellationToken },
            async (type, ct) => await GetByTypeRequiredAsync(type, ct).ConfigureAwait(false)).ConfigureAwait(false);

        return list;
    }

    /// <summary>
    /// Gets the reference data items for the specified <paramref name="names"/>.
    /// </summary>
    /// <param name="names">The reference data names.</param>
    /// <param name="includeInactive">Indicates whether to include inactive (<see cref="IReferenceData.IsInactive"/> equal <see langword="true"/>) entries.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="ReferenceDataMultiDictionary"/>.</returns>
    /// <remarks>Will return an empty collection where no <paramref name="names"/> are specified.</remarks>
    public async Task<ReferenceDataMultiDictionary> GetNamedAsync(IEnumerable<string> names, bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        var mc = new ReferenceDataMultiDictionary();

        if (names is not null)
        {
            var list = await PrefetchAsync(ReplaceNames(names), cancellationToken).ConfigureAwait(false);

            foreach (var name in list)
            {
                var coll = await GetByNameAsync(name, cancellationToken).ConfigureAwait(false);
                mc.Add(name, coll is null ? [] : (includeInactive ? coll.AllItems : coll.ActiveItems));
            }
        }

        return mc;
    }

    /// <summary>
    /// Normalizes the specified <paramref name="names"/> - each of which may be either a <see cref="Type"/>'s own name or its registered alternate name - to their corresponding
    /// definitive external name (see <see cref="GetAlternateNameMappings"/>), silently ignoring any unrecognized name.
    /// </summary>
    private IEnumerable<string> ReplaceNames(IEnumerable<string> names)
    {
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (_nameToType.TryGetValue(name, out var type) && _typeToName.TryGetValue(type, out var definitiveName))
                yield return definitiveName;
        }
    }

    /// <summary>
    /// Tries to get the <typeparamref name="TRef"/> <see cref="IReferenceData"/> item for the specified <paramref name="code"/>.
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <param name="code">The <see cref="IReferenceData.Code"/>.</param>
    /// <param name="item">The <typeparamref name="TRef"/> instance.</param>
    /// <returns><see langword="true"/> where found; otherwise, <see langword="false"/>.</returns>
    /// <remarks>Where the item (<see cref="IReferenceData"/>) is not found it will be created and <see cref="IReferenceData.SetInvalid"/> will be invoked; unless where <paramref name="code"/> is
    /// <see langword="null"/> in which case a <see langword="null"/> will also be returned.</remarks>
    public static bool TryGetByCode<TRef>(string? code, out TRef item) where TRef : IReferenceData, new()
    {
        if (code is not null && HasCurrent)
        {
            var rdc = Current.GetByType<TRef>();
            if (rdc is not null && rdc.TryGetByCode(code, out var rd))
            {
                item = (TRef)rd!;
                return true;
            }
        }

        item = new TRef { Code = code };
        ((IReferenceData)item).SetInvalid();
        return false;
    }

    /// <summary>
    /// Tries to get the <typeparamref name="TRef"/> <see cref="IReferenceData"/> item for the specified <paramref name="id"/>.
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <typeparam name="TId">The <see cref="IReferenceData{TId}"/> <see cref="IReferenceData.Id"/> <see cref="Type"/>.</typeparam>
    /// <param name="id">The <see cref="IReferenceData"/> <see cref="IReferenceData.Id"/>.</param>
    /// <param name="item">The <typeparamref name="TRef"/> instance.</param>
    /// <returns><see langword="true"/> where found; otherwise, <see langword="false"/>.</returns>
    /// <remarks>Where the item (<see cref="IReferenceData"/>) is not found it will be created and <see cref="IReferenceData.SetInvalid"/> will be invoked.</remarks>
    public static bool TryGetById<TRef, TId>(TId id, out TRef item) where TRef : IReferenceData<TId>, new()
    {
        if (id is not null && HasCurrent)
        {
            var rdc = Current.GetByType<TRef>();
            if (rdc is not null && rdc.TryGetById(id, out var rd))
            {
                item = (TRef)rd!;
                return true;
            }
        }

        item = new TRef { Id = id };
        ((IReferenceData)item).SetInvalid();
        return false;
    }

    /// <summary>
    /// Tries to get the <typeparamref name="TRef"/> <see cref="IReferenceData"/> item for the specified <paramref name="id"/>.
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <param name="id">The <see cref="IReferenceData"/> <see cref="IReferenceData.Id"/>.</param>
    /// <param name="item">The <typeparamref name="TRef"/> instance.</param>
    /// <returns><see langword="true"/> where found; otherwise, <see langword="false"/>.</returns>
    /// <remarks>Where the item (<see cref="IReferenceData"/>) is not found it will be created and <see cref="IReferenceData.SetInvalid"/> will be invoked.</remarks>
    public static bool TryGetById<TRef>(object id, out TRef item) where TRef : IReferenceData, new()
    {
        if (id is not null && HasCurrent)
        {
            var rdc = Current.GetByType<TRef>();
            if (rdc is not null && rdc.TryGetById(id, out var rd))
            {
                item = (TRef)rd!;
                return true;
            }
        }

        item = new TRef { Id = id };
        ((IReferenceData)item).SetInvalid();
        return false;
    }


    /// <summary>
    /// Performs a conversion from a mapping value to an instance of <typeparamref name="TRef"/>.
    /// </summary>
    /// <typeparam name="TRef">The <see cref="IReferenceData"/> <see cref="Type"/>.</typeparam>
    /// <typeparam name="T">The mapping value <see cref="Type"/>.</typeparam>
    /// <param name="name">The mapping name.</param>
    /// <param name="value">The mapping value.</param>
    /// <remarks>Where the item (<see cref="IReferenceData"/>) is not found it will be created and <see cref="IReferenceData.SetInvalid"/> will be invoked.</remarks>
    public static TRef ConvertFromMapping<TRef, T>(string name, T? value) where TRef : IReferenceData, new() where T : IComparable<T?>, IEquatable<T?>
    {
        if (value is not null && HasCurrent)
        {
            var rdc = Current.GetByType<TRef>();
            if (rdc is not null && rdc.TryGetByMapping(name, value, out var rd))
                return (TRef)rd!;
        }

        var rdx = new TRef();
        ((IReferenceData)rdx).SetInvalid();
        return rdx;
    }

    /// <summary>
    /// Gets all the <see cref="IReferenceData"/> types in the same namespace as <typeparamref name="TNamespace"/>.
    /// </summary>
    /// <typeparam name="TNamespace">The <see cref="Type"/> to infer the namespace.</typeparam>
    /// <returns>The <see cref="Type"/> list.</returns>
    public static IEnumerable<Type> GetAllTypesInNamespace<TNamespace>()
        => typeof(TNamespace).Assembly.GetTypes().Where(t => t.Namespace == typeof(TNamespace).Namespace && t.IsClass && !t.IsAbstract && typeof(IReferenceData).IsAssignableFrom(t));
}
