namespace CoreEx.Test.Unit.Operations;

public abstract class DatabaseOperationSubscriberTestsBase
{
    protected sealed class FixtureOptions
    {
        public string DomainName { get; set; } = "Proof.Domain";
        public bool MisbindOutbox { get; set; }
        public bool FailOutboxAfterInsert { get; set; }
        public bool UseEf { get; set; }
    }

    protected abstract ServiceProvider CreateProvider(FixtureOptions options);
    protected abstract string BusinessInsertSql { get; }
    protected abstract string BusinessCountSql { get; }
    protected abstract string OutboxCountSql { get; }
    protected abstract void BreakStore(IServiceProvider services);
    protected abstract void PrepareAttempt(IServiceProvider services, FixtureOptions options);
    protected abstract Task WriteBusinessAsync(IServiceProvider services, FixtureOptions options, Guid id, CancellationToken cancellationToken);

    [Test]
    public async Task Success_CommitsBusinessOutboxAndFencedResultTogether()
    {
        var options = new FixtureOptions();
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider, "tenant-a");

        var result = await RunAttemptAsync(provider, options, id, "tenant-a", async (services, args, ct) =>
        {
            AssertBindings(services);
            args.IsTrackedOperation.Should().BeTrue();
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            await args.SetOperationProgressAsync("half complete", ct);
            return args.SetOperationResultLocation(new Uri($"/results/{id:D}", UriKind.Relative));
        });

        result.IsSuccess.Should().BeTrue();
        var state = await ReadStateAsync(provider, id);
        state.Status.Should().Be(OperationStatus.Succeeded);
        state.Progress.Should().Be("half complete");
        state.ResultLocation.Should().Be($"/results/{id:D}");
        (await ReadCountsAsync(provider, id)).Should().Be((1, 1));

        var afterCancel = (await InScopeAsync(provider, null, sp => sp.GetRequiredService<IOperationStore>().RequestCancelAsync(id))).ThrowIfNull();
        afterCancel.Status.Should().Be(OperationStatus.Succeeded);
    }

    [Test]
    public async Task Success_CommitsInlineResultWithBusinessAndOutboxTogether()
    {
        var options = new FixtureOptions();
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider, "tenant-a");

        var result = await RunAttemptAsync(provider, options, id, "tenant-a", async (services, args, ct) =>
        {
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            return args.SetOperationResultData(new { value = id });
        });

        result.IsSuccess.Should().BeTrue();
        var state = await ReadStateAsync(provider, id);
        state.Status.Should().Be(OperationStatus.Succeeded);
        using var data = System.Text.Json.JsonDocument.Parse(state.ResultData.ThrowIfNull());
        data.RootElement.GetProperty("value").GetGuid().Should().Be(id);
        (await ReadCountsAsync(provider, id)).Should().Be((1, 1));
    }

    [Test]
    public async Task Retry_RollsBackWorkAndPersistsStatusIndependentlyBeforeCleanRetry()
    {
        var options = new FixtureOptions();
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider);

        var failed = await RunAttemptAsync(provider, options, id, null, async (services, args, ct) =>
        {
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            await args.SetOperationProgressAsync("waiting to retry", ct);
            args.SetOperationResultData(new { value = "discard on retry" });
            return new EventSubscriberRetryException("Transient failure.");
        });

        failed.Error.Should().BeOfType<EventSubscriberRedeliveryException>();
        var retrying = await ReadStateAsync(provider, id);
        retrying.Status.Should().Be(OperationStatus.Retrying);
        retrying.Progress.Should().Be("waiting to retry");
        retrying.ResultLocation.Should().BeNull();
        retrying.ResultData.Should().BeNull();
        (await ReadCountsAsync(provider, id)).Should().Be((0, 0));

        var succeeded = await RunAttemptAsync(provider, options, id, null, async (services, args, ct) =>
        {
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            args.SetOperationResultLocation(new Uri("/results/retried", UriKind.Relative));
            return Result.Success;
        });

        succeeded.IsSuccess.Should().BeTrue();
        var final = await ReadStateAsync(provider, id);
        final.Status.Should().Be(OperationStatus.Succeeded);
        final.Attempt.Should().Be(2);
        final.ResultLocation.Should().Be("/results/retried");
        final.ResultData.Should().BeNull();
        (await ReadCountsAsync(provider, id)).Should().Be((1, 1));
    }

    [Test]
    public async Task PermanentFailure_RollsBackWorkAndFinishedDeliveryDoesNotRunAgain()
    {
        var options = new FixtureOptions();
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider);
        var calls = 0;

        var result = await RunAttemptAsync(provider, options, id, null, async (services, args, ct) =>
        {
            calls++;
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            args.SetOperationResultLocation(new Uri("/not-a-result", UriKind.Relative));
            return new EventSubscriberDeadLetterException("Permanent failure.");
        });

        result.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        var state = await ReadStateAsync(provider, id);
        state.Status.Should().Be(OperationStatus.Failed);
        state.ResultLocation.Should().BeNull();
        (await ReadCountsAsync(provider, id)).Should().Be((0, 0));

        var redelivery = await RunAttemptAsync(provider, options, id, null, (_, _, _) => { calls++; return Task.FromResult(Result.Success); });
        redelivery.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        calls.Should().Be(1);
    }

    [Test]
    public async Task DeferredReply_IsRejectedAndRollsBackBusinessAndOutbox()
    {
        var options = new FixtureOptions();
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider);

        var result = await RunAttemptAsync(provider, options, id, null, async (services, args, ct) =>
        {
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            CoreEx.Events.Subscribing.Replies.EventReplyExtensions.DeferReply(args).Should().NotBeNull();
            return Result.Success;
        }, replyTo: "orders");

        result.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        (await ReadStateAsync(provider, id)).Status.Should().Be(OperationStatus.Failed);
        (await ReadCountsAsync(provider, id)).Should().Be((0, 0));
    }

    [Test]
    public async Task CancellationBeforeCompletion_RollsBackBusinessAndOutbox()
    {
        var options = new FixtureOptions();
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider);

        var result = await RunAttemptAsync(provider, options, id, null, async (services, args, ct) =>
        {
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            args.SetOperationResultLocation(new Uri("/not-a-result", UriKind.Relative));
            var requested = (await services.GetRequiredService<IOperationStore>().RequestCancelAsync(id, ct)).ThrowIfNull();
            requested.CancelRequestedOn.Should().NotBeNull();
            return Result.Success;
        });

        result.Error.Should().BeOfType<EventSubscriberHandledException>();
        var state = await ReadStateAsync(provider, id);
        state.Status.Should().Be(OperationStatus.Cancelled);
        state.ResultLocation.Should().BeNull();
        (await ReadCountsAsync(provider, id)).Should().Be((0, 0));
    }

    [Test]
    public async Task ReplacedClaim_RollsBackAndCannotCompleteTheNewOwnersOperation()
    {
        var options = new FixtureOptions();
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider);

        var result = await RunAttemptAsync(provider, options, id, null, async (services, args, ct) =>
        {
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            args.SetOperationResultLocation(new Uri("/not-a-result", UriKind.Relative));
            var store = services.GetRequiredService<IOperationStore>();
            var current = (await store.GetByIdAsync(id, ct)).ThrowIfNull();
            var original = new OperationClaim(id, current.ClaimOwner.ThrowIfNull(), current.Attempt, current.ClaimExpiresOn ?? throw new InvalidOperationException("The claim has no expiry."), false);
            (await store.ReleaseAsync(original, cancellationToken: ct)).Should().BeTrue();
            var replacement = await store.ClaimAsync(id, "replacement", TimeSpan.FromMinutes(1), ct);
            replacement.Outcome.Should().Be(OperationClaimOutcome.Claimed);
            return Result.Success;
        });

        result.Error.Should().BeOfType<EventSubscriberRedeliveryException>();
        var state = await ReadStateAsync(provider, id);
        state.Status.Should().Be(OperationStatus.Running);
        state.ClaimOwner.Should().Be("replacement");
        state.Attempt.Should().Be(2);
        state.ResultLocation.Should().BeNull();
        (await ReadCountsAsync(provider, id)).Should().Be((0, 0));
    }

    [Test]
    public async Task OutboxFailureAfterInsert_RollsBackCompletionAndBusinessThenRecordsRetry()
    {
        var options = new FixtureOptions { FailOutboxAfterInsert = true };
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider);

        var result = await RunAttemptAsync(provider, options, id, null, async (services, args, ct) =>
        {
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            args.SetOperationResultLocation(new Uri("/not-a-result", UriKind.Relative));
            return Result.Success;
        });

        result.Error.Should().BeOfType<EventSubscriberRedeliveryException>();
        var state = await ReadStateAsync(provider, id);
        state.Status.Should().Be(OperationStatus.Retrying);
        state.ResultLocation.Should().BeNull();
        (await ReadCountsAsync(provider, id)).Should().Be((0, 0));
    }

    [Test]
    public async Task MismatchedOutbox_RollsBackRatherThanCompleting()
    {
        var options = new FixtureOptions { MisbindOutbox = true };
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider);

        var result = await RunAttemptAsync(provider, options, id, null, async (services, _, ct) =>
        {
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            return Result.Success;
        });

        result.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        (await ReadStateAsync(provider, id)).Status.Should().Be(OperationStatus.Failed);
        (await ReadCountsAsync(provider, id)).Should().Be((0, 0));
    }

    [Test]
    public async Task ExistingOuterTransaction_IsRejectedBeforeHandlerOrClaim()
    {
        var options = new FixtureOptions();
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider);
        var calls = 0;

        var result = await InScopeAsync(provider, null, async services =>
        {
            PrepareAttempt(services, options);
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();
            return await unitOfWork.TransactionAsync(ct => InvokeAsync(id, null, "submit", (_, _, _) => { calls++; return Task.FromResult(Result.Success); }, ct));
        });

        result.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        calls.Should().Be(0);
        (await ReadStateAsync(provider, id)).Status.Should().Be(OperationStatus.Accepted);
    }

    [TestCase("missing")]
    [TestCase("name")]
    [TestCase("tenant")]
    [TestCase("domain")]
    [TestCase("unavailable")]
    public async Task InvalidOrUnavailableState_NeverInvokesHandler(string scenario)
    {
        var options = new FixtureOptions();
        var createOptions = new FixtureOptions { DomainName = scenario == "domain" ? "Other.Domain" : options.DomainName };
        using var creator = CreateProvider(createOptions);
        using var receiver = CreateProvider(options);
        var id = scenario == "missing" ? Guid.NewGuid() : await CreateOperationAsync(creator, scenario == "tenant" ? "other-tenant" : null);
        var calls = 0;

        var result = await RunAttemptAsync(receiver, options, id, null, (_, _, _) => { calls++; return Task.FromResult(Result.Success); },
            operationName: scenario == "name" ? "different" : "submit", configure: scenario == "unavailable" ? BreakStore : null);

        if (scenario == "unavailable")
            result.Error.Should().BeOfType<EventSubscriberRedeliveryException>();
        else
            result.Error.Should().BeOfType<EventSubscriberDeadLetterException>();

        calls.Should().Be(0);
        if (scenario != "missing")
            (await ReadStateAsync(creator, id)).Status.Should().Be(OperationStatus.Accepted);
    }

    [Test]
    public async Task EnvelopeTenantMismatch_IsRejectedWhenGenericTenantCheckIsDisabled()
    {
        var options = new FixtureOptions();
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider, "tenant-a");
        var calls = 0;

        var result = await InScopeAsync(provider, "tenant-a", services =>
        {
            PrepareAttempt(services, options);
            return InvokeAsync(id, "tenant-a", "submit", (_, _, _) => { calls++; return Task.FromResult(Result.Success); }, default, "tenant-b", disableTenantCheck: true);
        });

        result.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        calls.Should().Be(0);
        (await ReadStateAsync(provider, id)).Status.Should().Be(OperationStatus.Accepted);
    }

    [Test]
    public async Task FormatterChangingOperationMetadata_IsDeadLetteredWithoutInvokingHandler()
    {
        var options = new FixtureOptions();
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider);
        var other = await CreateOperationAsync(provider);
        var calls = 0;

        var result = await InScopeAsync(provider, null, services =>
        {
            PrepareAttempt(services, options);
            return InvokeAsync(id, null, "submit", (_, _, _) => { calls++; return Task.FromResult(Result.Success); }, default, formatter: new RedirectingFormatter(other));
        });

        result.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        calls.Should().Be(0);
        (await ReadStateAsync(provider, id)).Status.Should().Be(OperationStatus.Accepted);
        (await ReadStateAsync(provider, other)).Status.Should().Be(OperationStatus.Accepted);
    }

    [Test]
    public async Task EnlistedEfWrite_RollsBackWithTheBusinessTransaction()
    {
        var options = new FixtureOptions { UseEf = true };
        using var provider = CreateProvider(options);
        var id = await CreateOperationAsync(provider);

        var result = await RunAttemptAsync(provider, options, id, null, async (services, _, ct) =>
        {
            await WriteBusinessAsync(services, options, id, ct);
            QueueEvent(services, id);
            return new EventSubscriberRetryException("Rollback EF work.");
        });

        result.Error.Should().BeOfType<EventSubscriberRedeliveryException>();
        (await ReadStateAsync(provider, id)).Status.Should().Be(OperationStatus.Retrying);
        (await ReadCountsAsync(provider, id)).Should().Be((0, 0));
    }

    protected static async Task<string> ReadResourceAsync(string suffix)
    {
        var assembly = typeof(DatabaseOperationSubscriberTestsBase).Assembly;
        var name = assembly.GetManifestResourceNames().Single(x => x.EndsWith(suffix, StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name).ThrowIfNull());
        return await reader.ReadToEndAsync();
    }

    private static void AssertBindings(IServiceProvider services)
    {
        var unitOfWork = services.GetRequiredService<IUnitOfWork>().Should().BeAssignableTo<IDatabaseUnitOfWork>().Subject;
        var database = services.GetRequiredService<CoreEx.Database.IDatabase>();
        unitOfWork.Database.Should().BeSameAs(database);
        services.GetRequiredService<IOperationStore>().Should().BeAssignableTo<IDatabaseBound>().Subject.Database.Should().BeSameAs(database);
        unitOfWork.Outbox.Should().BeAssignableTo<IDatabaseBound>().Subject.Database.Should().BeSameAs(database);
        database.CurrentTransaction.Should().NotBeNull();
        database.CurrentTransaction!.Connection.Should().BeSameAs(database.Connection);
    }

    private static void QueueEvent(IServiceProvider services, Guid id)
        => services.GetRequiredService<IUnitOfWork>().Events.Add(id.ToString("N"), new EventData { Title = "proof.result.created", Source = new Uri("urn:proof"), Key = id.ToString("D") });

    private static Task<Guid> CreateOperationAsync(ServiceProvider provider, string? tenant = null)
        => InScopeAsync(provider, tenant, async services => (await services.GetRequiredService<IOperationStore>().CreateAsync("submit", CompositeKey.Create(Guid.NewGuid().ToString("N")), "owner")).State.OperationId);

    private static Task<OperationState> ReadStateAsync(ServiceProvider provider, Guid id)
        => InScopeAsync(provider, null, async services => (await services.GetRequiredService<IOperationStore>().GetByIdAsync(id)).ThrowIfNull());

    private Task<(int Business, int Outbox)> ReadCountsAsync(ServiceProvider provider, Guid id)
        => InScopeAsync(provider, null, async services =>
        {
            var database = services.GetRequiredService<CoreEx.Database.IDatabase>();
            var business = await database.Statement(BusinessCountSql).Param("Id", id).ScalarAsync<int>();
            var outbox = await database.Statement(OutboxCountSql).Param("Destination", id.ToString("N")).ScalarAsync<int>();
            return (business, outbox);
        });

    private Task<Result> RunAttemptAsync(ServiceProvider provider, FixtureOptions options, Guid id, string? tenant,
        Func<IServiceProvider, EventSubscriberArgs, CancellationToken, Task<Result>> handler, string operationName = "submit", Action<IServiceProvider>? configure = null, string? replyTo = null)
        => InScopeAsync(provider, tenant, services =>
        {
            configure?.Invoke(services);
            PrepareAttempt(services, options);
            return InvokeAsync(id, tenant, operationName, handler, default, replyTo: replyTo);
        });

    private static Task<Result> InvokeAsync(Guid id, string? tenant, string operationName, Func<IServiceProvider, EventSubscriberArgs, CancellationToken, Task<Result>> handler, CancellationToken cancellationToken, string? eventTenantOverride = null, bool disableTenantCheck = false, EventFormatter? formatter = null, string? replyTo = null)
    {
        var subscriber = new TestSubscriber(handler, formatter) { TenantIdMismatchHandling = disableTenantCheck ? null : ErrorHandling.Catastrophic };
        subscriber.Behaviors.Add(new DatabaseOperationSubscriberBehavior());
        var @event = new EventData { Id = Guid.NewGuid().ToString("D"), Title = "proof.domain.command.submit", Source = new Uri("urn:proof"), TenantId = eventTenantOverride ?? tenant, OperationId = id.ToString("D"), OperationName = operationName };
        if (replyTo is not null)
        {
            @event.MessageType = CoreEx.Events.MessageType.Command;
            @event.ReplyTo = replyTo;
        }

        return subscriber.ReceiveAsync(new EventFormatter().ConvertToCloudEvent(@event), new EventSubscriberArgs(), cancellationToken);
    }

    private static async Task<T> InScopeAsync<T>(ServiceProvider provider, string? tenant, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = provider.CreateAsyncScope();
        var context = new CoreEx.ExecutionContext { ServiceProvider = scope.ServiceProvider, TenantId = tenant };
        CoreEx.ExecutionContext.SetCurrent(context);
        try
        {
            return await action(scope.ServiceProvider);
        }
        finally
        {
            CoreEx.ExecutionContext.Reset();
        }
    }

    private sealed class RedirectingFormatter(Guid operationId) : EventFormatter
    {
        public override EventData ConvertFromCloudEvent(CloudNative.CloudEvents.CloudEvent cloudEvent)
        {
            var @event = base.ConvertFromCloudEvent(cloudEvent);
            @event.OperationId = operationId.ToString("D");
            return @event;
        }
    }

    private sealed class TestSubscriber(Func<IServiceProvider, EventSubscriberArgs, CancellationToken, Task<Result>> handler, EventFormatter? formatter = null)
        : EventSubscriberBase(formatter ?? new EventFormatter(), NullLogger<EventSubscriberBase>.Instance)
    {
        public new Task<Result> ReceiveAsync(CloudNative.CloudEvents.CloudEvent cloudEvent, EventSubscriberArgs args, CancellationToken cancellationToken)
            => base.ReceiveAsync(cloudEvent, args, cancellationToken);

        protected override Task<Result> OnReceiveAsync(EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken)
            => handler(CoreEx.ExecutionContext.Current.ServiceProvider.ThrowIfNull(), args, cancellationToken);
    }
}
