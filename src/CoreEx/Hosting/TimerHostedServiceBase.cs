namespace CoreEx.Hosting;

/// <summary>
/// Represents a base class for an <see cref="IHostedService"/> based on an <see cref="Interval"/> to <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> work.
/// </summary>
/// <remarks>Each timer-based invocation of the <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> will be managed within the context of a new Dependency Injection (DI)
/// <see cref="ServiceProviderServiceExtensions.CreateScope">scope</see>.
/// <para>A <see cref="OneOffIntervalAdjust(TimeSpan)"/> is provided to enable a one-off change to the timer where required.</para></remarks>
public abstract class TimerHostedServiceBase : HostedServiceBase
{
    private readonly SemaphoreSlim _signal = new(0);
    private Task? _backgroundTask;
    private CancellationTokenSource? _backgroundCts;
    private CancellationTokenSource? _delayCts;
    private TimeSpan? _oneOffInterval;

    /// <summary>
    /// Initializes a new instance of the <see cref="TimerHostedServiceBase"/> class.
    /// </summary>
    /// <param name="serviceProvider">The <see cref="IServiceProvider"/>.</param>
    /// <param name="logger">The <see cref="ILogger"/>.</param>
    public TimerHostedServiceBase(IServiceProvider serviceProvider, ILogger logger) : base(serviceProvider, logger) => ArePauseAndResumeSupported = true;

    /// <summary>
    /// Gets or sets the action to configure the <see cref="ExecutionContext"/> prior to executing the <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> method.
    /// </summary>
    public Action<ExecutionContext>? ExecutionContextConfigure { get; set; }

    /// <summary>
    /// Gets or sets the <i>first</i> timer start interval. 
    /// </summary>
    /// <remarks>Defaults to <see cref="Interval"/>. This is used as a maximum, in that the actual start is determined using a random value up to this value to ensure staggering of execution where multiple hosts are triggered at the same time.</remarks>
    public TimeSpan FirstInterval { get; set => field = SetValueWhenStatusIsInitializedOnly(value); }

    /// <summary>
    /// Gets or sets the timer interval <see cref="TimeSpan"/>.
    /// </summary>
    /// <remarks>Defaults to 500 milliseconds.</remarks>
    public TimeSpan Interval { get; set => field = SetValueWhenStatusIsInitializedOnly(value); } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets or sets the timer start interval after an unhandled <see cref="Exception"/> that occurs during the execution where <see cref="PauseOnUnhandledException"/> is <see langword="false"/>.
    /// </summary>
    /// <remarks>Defaults to <see cref="Interval"/>.</remarks>
    public TimeSpan OnUnhandledInterval { get; set => field = SetValueWhenStatusIsInitializedOnly(value); }

    /// <summary>
    /// Indicates whether to automatically halt the service on an unhandled <see cref="Exception"/> that occurs during the execution of the <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> method.
    /// </summary>
    /// <returns><see langword="true"/> indicates that the service should be <see cref="ServiceStatus.Paused"/>; otherwise, <see langword="false"/> indicates to continue executing after the next interval.</returns>
    /// <remarks>Defaults to <see langword="true"/>.</remarks>
    public bool PauseOnUnhandledException { get; set => field = SetValueWhenStatusIsInitializedOnly(value); } = true;

    /// <summary>
    /// Gets or sets the <see cref="ResiliencePipeline{T}"/> used to protect each <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> tick with a self-pausing/self-resuming circuit breaker.
    /// </summary>
    /// <remarks>Defaults to <see langword="null"/> - opt-in, so an existing subclass sees no behavior change unless it explicitly sets this. When set, a tick's failure is observed by the pipeline (and,
    /// on a sustained ratio, pauses this instance via its own already-working <see cref="HostedServiceBase.PauseAsync(CancellationToken)"/>/<see cref="HostedServiceBase.ResumeAsync(CancellationToken)"/> -
    /// no new state machine is needed) rather than being handled by <see cref="OnUnhandledException(Exception)"/>/<see cref="PauseOnUnhandledException"/>, which remains available purely as a fallback for
    /// something unexpected outside the wrapped call. See <see cref="CreateDefaultResiliency(int, TimeSpan?, TimeSpan?, TimeSpan?, double)"/> for a convenience factory.</remarks>
    public ResiliencePipeline<Result>? Resiliency { get; set => field = SetValueWhenStatusIsInitializedOnly(value); }

    /// <summary>
    /// Indicates whether a subclass applies <see cref="Resiliency"/> itself, at its own granularity, from within <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/>.
    /// </summary>
    /// <remarks>Defaults to <see langword="false"/> (the generic per-tick wrap applies <see cref="Resiliency"/>, when set). A subclass that applies it at a finer granularity itself (e.g. per work
    /// item within a tick, rather than per tick) should override this to return <see langword="true"/> - otherwise the same failures would be recorded twice into one pipeline's sliding window
    /// (once per finer-grained attempt, once for the whole tick), diluting the failure ratio the finer-grained wrapping is meant to observe.</remarks>
    protected virtual bool IsSelfApplyingResiliency => false;

    /// <summary>
    /// Creates the default-shaped <see cref="Resiliency"/> pipeline (wired to this instance's own pause/resume), with caller-overridable thresholds.
    /// </summary>
    /// <remarks>The <c>owner => owner.Logger</c> wiring can only be written inside this class hierarchy, since <see cref="HostedServiceBase.Logger"/> is protected - this is why the factory lives here
    /// rather than as an external static class.</remarks>
    protected static ResiliencePipeline<Result> CreateDefaultResiliency(int minimumThroughput = 5, TimeSpan? samplingDuration = null, TimeSpan? breakDuration = null, TimeSpan? maxBreakDuration = null, double failureRatio = 0.1)
        => CircuitBreakerResiliency<TimerHostedServiceBase>.Create(
            "Timer hosted service",
            owner => owner.Logger,
            (owner, pause, ct) => owner.PauseAsync(ct),
            (owner, ct) => owner.ResumeAsync(ct),
            null, minimumThroughput, samplingDuration, breakDuration, maxBreakDuration, failureRatio);

    /// <summary>
    /// Gets or sets the maximum number of consecutive immediate executions (i.e. without an interval) before forcing a sleep interval.
    /// </summary>
    /// <remarks>Defaults to 100. This is a safety mechanism to prevent runaway execution where the <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> method continually returns <see langword="true"/> indicating to execute immediately without an interval.</remarks>
    public int MaxConsecutiveExecutions { get; set => field = SetValueWhenStatusIsInitializedOnly(value.ThrowIfLessThanOrEqualToZero()); } = 100;

    /// <summary>
    /// Gets the last execution <see cref="DateTimeOffset"/>.
    /// </summary>
    public DateTimeOffset LastExecuted { get; protected set; } = DateTimeOffset.MinValue;

    /// <summary>
    /// Gets the last execution <see cref="Exception"/>; <see langword="null"/> indicates success.
    /// </summary>
    public Exception? LastException { get; protected set; }

    /// <summary>
    /// Provides an opportunity to explicitly handle an unhandled <see cref="Exception"/> that occurs during the execution of the <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> method.
    /// </summary>
    /// <param name="exception">The unhandled <see cref="Exception"/>.</param>
    /// <returns><see langword="true"/> indicates that the service should be <see cref="ServiceStatus.Paused"/>; otherwise, <see langword="false"/> indicates to continue executing after the next interval.</returns>
    /// <remarks>The <paramref name="exception"/> is automatically logged prior to invoking this method.
    /// <para>The default result is the <see cref="PauseOnUnhandledException"/>.</para>
    /// <para>Also, consider using the <see cref="OneOffTrigger(TimeSpan?)"/> to adjust the next interval where applicable.</para></remarks>
    protected virtual bool OnUnhandledException(Exception exception) => PauseOnUnhandledException;

    /// <inheritdoc/>
    protected async override Task OnInitializeAsync(CancellationToken cancellationToken)
    {
        // Execute the base initialization to ensure potential dependencies are available.
        await base.OnInitializeAsync(cancellationToken).ConfigureAwait(false);

        // Helper to get the default-value where the provided value is not valid (i.e. less than or equal to zero); otherwise, returns the provided value.
        static TimeSpan GetDefault(TimeSpan value, TimeSpan defaultValue) => value <= TimeSpan.Zero ? defaultValue : value;

        // Get the configuration-based settings.
        Interval = Internal.GetConfigurationValueWithFallback<TimeSpan>($"CoreEx:Host:Services:{ServiceConfigurationSectionName}:Interval", "CoreEx:Host:Services:Interval", Interval, Configuration).ThrowWhen(interval => interval <= TimeSpan.Zero, nameof(Interval), "Interval must be positive.");
        FirstInterval = Internal.GetConfigurationValueWithFallback<TimeSpan>($"CoreEx:Host:Services:{ServiceConfigurationSectionName}:FirstInterval", "CoreEx:Host:Services:FirstInterval", GetDefault(FirstInterval, Interval), Configuration).ThrowWhen(firstInterval => firstInterval <= TimeSpan.Zero, nameof(FirstInterval), "FirstInterval must be positive.");
        OnUnhandledInterval = Internal.GetConfigurationValueWithFallback<TimeSpan>($"CoreEx:Host:Services:{ServiceConfigurationSectionName}:OnUnhandledInterval", "CoreEx:Host:Services:OnUnhandledInterval", GetDefault(OnUnhandledInterval, Interval), Configuration).ThrowWhen(onUnhandledInterval => onUnhandledInterval <= TimeSpan.Zero, nameof(OnUnhandledInterval), "OnUnhandledInterval must be positive.");
        PauseOnUnhandledException = Internal.GetConfigurationValueWithFallback<bool>($"CoreEx:Host:Services:{ServiceConfigurationSectionName}:PauseOnUnhandledException", "CoreEx:Host:Services:PauseOnUnhandledException", PauseOnUnhandledException, Configuration);
        MaxConsecutiveExecutions = Internal.GetConfigurationValueWithFallback<int>($"CoreEx:Host:Services:{ServiceConfigurationSectionName}:MaxConsecutiveExecutions", "CoreEx:Host:Services:MaxConsecutiveExecutions", MaxConsecutiveExecutions, Configuration).ThrowWhen(max => max <= 0, nameof(MaxConsecutiveExecutions), "MaxConsecutiveExecutions must be positive.");

        if (Logger.IsEnabled(LogLevel.Information))
            Logger.LogInformation("{ServiceName} settings: Interval={Interval}, FirstInterval={FirstInterval}, OnUnhandledInterval={OnUnhandledInterval}, PauseOnUnhandledException={PauseOnUnhandledException}, MaxConsecutiveExecutions={MaxConsecutiveExecutions}",
                ServiceName, Interval, FirstInterval, OnUnhandledInterval, PauseOnUnhandledException, MaxConsecutiveExecutions);
    }

    /// <inheritdoc/>
    protected sealed override async Task<ServiceStatus> OnStartAsync(CancellationToken cancellationToken)
    {
        if (Logger.IsEnabled(LogLevel.Debug))
            Logger.LogDebug("{ServiceName} starting. Timer first/interval {FirstInterval}/{Interval}.", ServiceName, FirstInterval, Interval);

        _backgroundCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await OnStartingAsync(_backgroundCts.Token).ConfigureAwait(false);

        // Publish the runnable state before launching; an early tick while Starting would otherwise wait indefinitely for a signal.
        lock (SyncLock)
        {
            if (Status == ServiceStatus.Starting)
                Status = ServiceStatus.Sleeping;
        }

        // Start the background loop.
        _backgroundTask = Task.Run(async () =>
        {
            try
            {
                await RunPeriodicAsync(_backgroundCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ex.IsCanceled())
            {
                if (Logger.IsEnabled(LogLevel.Critical))
                    Logger.LogCritical(ex, "{ServiceName} background task failed unexpectedly.", ServiceName);
            }
        }, _backgroundCts.Token);

        // And, ... sleep.
        return ServiceStatus.Sleeping;
    }

    /// <summary>
    /// Triggered when the <see cref="TimerHostedServiceBase"/> is starting (prior to initiating the timer).
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    protected virtual Task OnStartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Performs the asynchronous background loop.
    /// </summary>
    private async Task RunPeriodicAsync(CancellationToken cancellationToken)
    {
        // Initial staggered (pseudo jitter) delay.
        var maxMs = Math.Max(1, (int)Math.Min(FirstInterval.TotalMilliseconds, (double)int.MaxValue));
        var nextInterval = TimeSpan.FromMilliseconds(Random.Shared.Next(1, maxMs + 1));

        // Loop-de-loop until cancellation is requested.
        while (!cancellationToken.IsCancellationRequested)
        {
            // Wait for either the interval to expire or an explicit signal.
            try
            {
                if (nextInterval == Timeout.InfiniteTimeSpan)
                    await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);
                else
                {
                    // The signal wait shares the per-iteration token so that the losing wait is cancelled (and dequeued from the semaphore); otherwise, abandoned waiters accumulate and swallow subsequent signals.
                    var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    Volatile.Write(ref _delayCts, delayCts);
                    try
                    {
                        var delayTask = Task.Delay(nextInterval, delayCts.Token);
                        var signalTask = _signal.WaitAsync(delayCts.Token);
                        await Task.WhenAny(delayTask, signalTask).ConfigureAwait(false);
                    }
                    finally
                    {
                        Interlocked.CompareExchange(ref _delayCts, null, delayCts);
                        TryCancel(delayCts);
                        delayCts.Dispose();
                    }
                }
            }
            catch (Exception ex) when (ex.IsCanceled()) { break; }

            if (cancellationToken.IsCancellationRequested)
                break;

            lock (SyncLock)
            {
                // Where not currently sleeping, then we need to wait for a status change.
                if (!Status.IsAsleep)
                {
                    nextInterval = Timeout.InfiniteTimeSpan;
                    continue;
                }

                LastException = null;
                Status = ServiceStatus.Running;

                if (Logger.IsEnabled(LogLevel.Debug))
                    Logger.LogDebug("{ServiceName} execution triggered.", ServiceName);
            }

            // Do the actual work!
            try
            {
                await ScopedExecuteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (ex.IsCanceled())
                    break;

                ExceptionHandling(ex);
            }

            // Confirm the status and determine next interval.
            if (!ManageStatusAndGetNextInterval(out nextInterval))
                break;
        }
    }

    /// <summary>
    /// Orchestrates the scoped execution.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="Task"/> that represents the long running operation.</returns>
    private async Task ScopedExecuteAsync(CancellationToken cancellationToken)
    {
        var immediate = false;
        int consecutiveExecutionCount = 0;

        do
        {
            // Where the cancellation token is requested, exit the loop and stop processing.
            if (cancellationToken.IsCancellationRequested)
                break;

            // Manage the status and confirm can keep running.
            if (!ManageStatusAndGetNextInterval(out _, checkCanKeepRunningStatus: true))
                break;

            await CoreEx.ExecutionContext.RunScopedAsync(ServiceProvider, async (ec, scopedCancellationToken) =>
            {
                await HostedServiceInvoker.InvokeAsync(this, async (_, cancellationToken) =>
                {
                    // Enable logging scope data.
                    var sd = new Dictionary<string, object?>();
                    AddLoggingScope(sd);

                    using (Logger.BeginScope(sd))
                    {
                        // Execute the work!
                        try
                        {
                            if (Resiliency is null || IsSelfApplyingResiliency)
                            {
                                immediate = await OnExecuteAsync(ec, cancellationToken).ConfigureAwait(false);
                            }
                            else
                            {
                                // Where configured, a tick's failure is observed by the resiliency pipeline (and, on a sustained ratio, self-pauses this instance) rather than by OnUnhandledException -
                                // swallowed here (not passed to ExceptionHandling) so the two mechanisms don't both react to the same failure.
                                var context = ResilienceContextPool.Shared.Get(cancellationToken);
                                try
                                {
                                    context.Properties.Set(ResilienceOwner<TimerHostedServiceBase>.PropertyKey, this);

                                    var result = await Resiliency.ExecuteAsync(async rc =>
                                    {
                                        try
                                        {
                                            immediate = await OnExecuteAsync(ec, rc.CancellationToken).ConfigureAwait(false);
                                            return Result.Success;
                                        }
                                        catch (Exception ex) when (!ex.IsCanceled())
                                        {
                                            return Result.Fail(ex);
                                        }
                                    }, context).ConfigureAwait(false);

                                    if (result.IsFailure)
                                    {
                                        immediate = false;
                                        if (Logger.IsEnabled(LogLevel.Error))
                                            Logger.LogError(result.Error, "{ServiceName} execution failed (observed by circuit breaker): {Error}", ServiceName, result.Error?.Message);
                                    }
                                }
                                finally
                                {
                                    ResilienceContextPool.Shared.Return(context);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            if (ex.IsCanceled())
                                return;

                            immediate = false;
                            ExceptionHandling(ex);
                        }
                    }
                }, scopedCancellationToken).ConfigureAwait(false);
            }, ExecutionContextConfigure is null ? null : (_, ec) => ExecutionContextConfigure(ec), cancellationToken).ConfigureAwait(false);

            if (immediate && ++consecutiveExecutionCount > MaxConsecutiveExecutions)
            {
                immediate = false;
                if (Logger.IsEnabled(LogLevel.Warning))
                    Logger.LogWarning("{ServiceName} exceeded {Max} consecutive executions, forcing sleep.", ServiceName, MaxConsecutiveExecutions);
            }
        }
        while (immediate);
    }

    /// <summary>
    /// Provides the common/standardized exception handling.
    /// </summary>
    private void ExceptionHandling(Exception ex)
    {
        lock (SyncLock)
        {
            LastException = ex;

            // Stop where requested; otherwise, swallow and continue.
            if (OnUnhandledException(ex))
            {
                OneOffIntervalAdjustInternal(Timeout.InfiniteTimeSpan);
                if (Logger.IsEnabled(LogLevel.Critical))
                    Logger.LogCritical(ex, "{ServiceName} pausing due to failure: {Error}", ServiceName, ex.Message);
            }
            else
            {
                OneOffIntervalAdjustInternal(OnUnhandledInterval);
                if (Logger.IsEnabled(LogLevel.Error))
                    Logger.LogError(ex, "{ServiceName} failure; continuation in {NextInterval}: {Error}", ServiceName, _oneOffInterval ?? Interval, ex.Message);
            }
        }
    }

    /// <summary>
    /// Manage the status and report accordingly and advise whether can continue.
    /// </summary>
    private bool ManageStatusAndGetNextInterval(out TimeSpan nextInterval, bool checkCanKeepRunningStatus = false)
    {
        lock (SyncLock)
        {
            if (Status.IsStop)
            {
                nextInterval = Timeout.InfiniteTimeSpan;
                return false;
            }

            var interval = _oneOffInterval ?? Interval;
            _oneOffInterval = null;

            if (interval == Timeout.InfiniteTimeSpan)
            {
                if (Status != ServiceStatus.Paused)
                {
                    Status = ServiceStatus.Paused;
                    if (LastException is null && Logger.IsEnabled(LogLevel.Warning))
                        Logger.LogWarning("{ServiceName} execution completed. Paused with no scheduled continuation.", ServiceName);
                }

                nextInterval = Timeout.InfiniteTimeSpan;
            }
            else
            {
                if (!Status.IsAsleep)
                {
                    LastExecuted = DateTimeOffset.UtcNow;

                    if (Status.IsRunning && checkCanKeepRunningStatus)
                    {
                        Status = ServiceStatus.Running; // Forces report of health.
                        nextInterval = interval;
                        return true;
                    }

                    Status = ServiceStatus.Sleeping;
                    if (Logger.IsEnabled(LogLevel.Debug))
                        Logger.LogDebug("{ServiceName} execution completed. Sleeping with continuation in {Interval}.", ServiceName, interval);

                    nextInterval = interval;
                }
                else
                {
                    nextInterval = interval;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Triggered to perform the work within a <i>scoped</i> <see cref="ExecutionContext"/>.
    /// </summary>
    /// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><see langword="true"/> indicates that the <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> should be re-executed immediately (without an interval); otherwise, 
    /// <see langword="false"/> to re-execute after the configured <see cref="Interval"/>.</returns>
    /// <remarks>Each timer-based invocation of the <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> will be managed within the context of a new Dependency Injection (DI)
    /// <see cref="ServiceProviderServiceExtensions.CreateScope">scope</see> and corresponding <see cref="ExecutionContext"/>.</remarks>
    protected abstract Task<bool> OnExecuteAsync(ExecutionContext executionContext, CancellationToken cancellationToken);

    /// <inheritdoc/>
    protected override Task OnPauseAsync(CancellationToken cancellationToken)
    {
        lock (SyncLock)
        {
            _oneOffInterval = Timeout.InfiniteTimeSpan;
            SignalWakeUp();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    protected override Task OnResumeAsync(CancellationToken cancellationToken)
    {
        lock (SyncLock)
        {
            if (Status == ServiceStatus.Resuming)
            {
                _oneOffInterval = Interval;
                Status = ServiceStatus.Sleeping;
                LastException = null;

                if (Logger.IsEnabled(LogLevel.Information))
                    Logger.LogInformation("{ServiceName} resumed. Status reset to Sleeping.", ServiceName);

                SignalWakeUp();
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Triggered when the application host is performing a graceful shutdown.
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/></param>
    protected sealed override async Task OnStopAsync(CancellationToken cancellationToken)
    {
        try
        {
            TryCancel(Volatile.Read(ref _delayCts));
            TryCancel(_backgroundCts);
        }
        finally
        {
            try
            {
                if (_backgroundTask != null)
                    await _backgroundTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex.IsCanceled())
            {
                // Graceful shutdown timeout exceeded - this is acceptable.
            }
        }

        await OnStoppingAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Triggered when the <see cref="TimerHostedServiceBase"/> is stopping (after <see cref="OnExecuteAsync"/> has stopped).
    /// </summary>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    protected virtual Task OnStoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    protected override HealthCheckResult OnReportHealthStatus(Dictionary<string, object> data)
    {
        data.Add("interval", Interval.ToString());
        data.Add("firstInterval", FirstInterval.ToString());
        data.Add("onUnhandledInterval", OnUnhandledInterval.ToString());
        data.Add("pauseOnUnhandledException", PauseOnUnhandledException);
        data.Add("maxConsecutiveExecutions", MaxConsecutiveExecutions);
        data.Add("lastExecuted", LastExecuted);

        return Status.IsPause
            ? HealthCheckResult.Degraded("Service is in a paused state.", null, data)
            : (LastException is null ? HealthCheckResult.Healthy(null, data) : HealthCheckResult.Degraded(null, LastException, data));
    }

    /// <summary>
    /// Provides an opportunity to add additional logging scope data for the <see cref="ILogger"/> during the execution of the <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> method.
    /// </summary>
    /// <param name="data">The <see cref="IDictionary{TKey, TValue}"/> to add scope data to.</param>
    protected virtual void AddLoggingScope(IDictionary<string, object?> data) { }

    /// <summary>
    /// Provides an opportunity to make a one-off change to the underlying timer to trigger using the specified <paramref name="oneOffInterval"/>.
    /// </summary>
    /// <param name="oneOffInterval">The one-off interval.</param>
    /// <remarks>A negative <paramref name="oneOffInterval"/> will result in <see cref="Timeout.InfiniteTimeSpan"/> leading to a status change to paused.</remarks>
    protected void OneOffIntervalAdjust(TimeSpan oneOffInterval)
    {
        lock (SyncLock)
        {
            OneOffIntervalAdjustInternal(oneOffInterval);
        }
    }

    /// <summary>
    /// Adjusts the interval for the next scheduled execution to a one-off value, overriding the regular interval for a single occurrence.
    /// </summary>
    private void OneOffIntervalAdjustInternal(TimeSpan oneOffInterval)
    {
        if (Status.IsStop)
            return;

        if (oneOffInterval < TimeSpan.Zero)
            oneOffInterval = Timeout.InfiniteTimeSpan;

        _oneOffInterval = oneOffInterval;
        SignalWakeUp();
    }

    /// <summary>
    /// Provides an opportunity to explicitly trigger the service execution versus waiting for the next scheduled interval.
    /// </summary>
    /// <param name="oneOffInterval">The one-off interval before triggering; defaults to <c>null</c> which represents an immediate trigger.</param>
    /// <remarks>A negative <paramref name="oneOffInterval"/> will result in <see cref="Timeout.InfiniteTimeSpan"/> leading to a status change to paused.
    /// <para>Invokes the <see cref="OneOffIntervalAdjust(TimeSpan)"/> internally to perform.</para></remarks>
    public void OneOffTrigger(TimeSpan? oneOffInterval = null) => OneOffIntervalAdjust(oneOffInterval ?? TimeSpan.Zero);

    /// <summary>
    /// Signals the background loop to wake up immediately by canceling any active delay and releasing the semaphore.
    /// </summary>
    private void SignalWakeUp()
    {
        TryCancel(Volatile.Read(ref _delayCts));

        try
        {
            if (_signal.CurrentCount == 0)
                _signal.Release();
        }
        catch (ObjectDisposedException) { } // Disposed; there is nothing left to wake.
    }

    /// <summary>
    /// Cancels the <paramref name="cts"/> where not <c>null</c>, ignoring where already disposed (the background loop may concurrently complete and dispose it).
    /// </summary>
    private static void TryCancel(CancellationTokenSource? cts)
    {
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException) { }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            TryCancel(_backgroundCts);
            TryCancel(Interlocked.Exchange(ref _delayCts, null));

            try
            {
                _signal?.Dispose();
                _backgroundCts?.Dispose();
            }
            catch { }
            finally
            {
                _backgroundTask = null;
                _backgroundCts = null;
            }
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Performs a one-off <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> of the service work outside of the timer-based schedule.
    /// </summary>
    /// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><see langword="true"/> indicates that the <see cref="OnExecuteAsync(ExecutionContext, CancellationToken)"/> should be re-executed immediately (without an interval); otherwise, 
    /// <see langword="false"/> to re-execute after the configured <see cref="Interval"/>.</returns>
    /// <remarks><b>Warning:</b> this is intended for advanced scenarios, such as testing, and improper usage may result in unexpected behavior.</remarks>
    public async Task<bool> OneOffExecuteAsync(ExecutionContext executionContext, CancellationToken cancellationToken) => await OnExecuteAsync(executionContext, cancellationToken).ConfigureAwait(false);
}
