namespace CoreEx.AspNetCore.Test.Unit;

[TestFixture(typeof(WebApi), typeof(Microsoft.AspNetCore.Mvc.IActionResult))]
[TestFixture(typeof(CoreEx.AspNetCore.Http.WebApi), typeof(IResult))]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class WebApiPublishWaitTests<TWebApi, TResult> : WithApiTester<Api.Program> where TWebApi : WebApi<TResult>
{
    [TestCase("data", HttpStatusCode.OK)]
    [TestCase("null", HttpStatusCode.OK)]
    [TestCase("location", HttpStatusCode.SeeOther)]
    [TestCase("none", HttpStatusCode.NoContent)]
    public async Task Wait_ReturnsTerminalSuccessAndRetainsOperationLocation(string outcome, HttpStatusCode status)
    {
        ConfigureWait();
        var request = Request("wait=1");
        request.PathBase = "/gateway";
        request.Headers.IfNoneMatch = "*";
        Guid id = default;
        var options = Options(sp => new ReadyPublisher(async (events, ct) =>
        {
            id = GetOperationId(events);
            var store = sp.GetRequiredService<IOperationStore>();
            var claim = (await store.ClaimAsync(id, "worker", TimeSpan.FromMinutes(1), ct)).Claim.ThrowIfNull();
            var completion = outcome switch
            {
                "data" => OperationCompletion.Succeeded(resultData: """{"answer":42}"""),
                "null" => OperationCompletion.Succeeded(resultData: "null"),
                "location" => OperationCompletion.Succeeded(resultLocation: "/products/123"),
                _ => OperationCompletion.Succeeded()
            };
            (await store.CompleteAsync(claim, completion, ct)).Should().NotBeNull();
        }));

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(status);

        response.Response.Headers.GetValues("Operation-Location").Should().ContainSingle().Which.Should().Be($"/gateway/operations/{id:D}");
        response.Response.Headers.GetValues("Preference-Applied").Should().ContainSingle().Which.Should().Be("wait");
        response.Response.Headers.Vary.Should().Contain("Prefer");
        response.Response.Headers.CacheControl.ThrowIfNull().ToString().Should().Be("no-store, private");
        if (status == HttpStatusCode.OK)
        {
            var content = response.GetContent().ThrowIfNull();
            content.Should().Be(outcome == "null" ? "null" : """{"answer":42}""");
            var representationTag = CoreEx.Entities.ETag.Generate([content]);
            CoreEx.Entities.ETag.ParseETag(response.Response.Headers.ETag.ThrowIfNull().ToString()).Should().Be(representationTag);
            var stored = (await Test.Services.GetRequiredService<InMemoryOperationStore>().GetByIdAsync(id)).ThrowIfNull();
            representationTag.Should().NotBe(stored.ETag);
        }
        else
        {
            response.GetContent().Should().BeNullOrEmpty();
            if (status == HttpStatusCode.SeeOther)
                response.Response.Headers.Location.ThrowIfNull().ToString().Should().Be("/gateway/products/123");
        }
    }

    [TestCase("failed", "operation-failed")]
    [TestCase("canceled", "operation-canceled")]
    [TestCase("expired", "operation-expired")]
    public void Wait_ReturnsStateSpecificConflictWithoutPrivateDiagnostics(string outcome, string errorCode)
    {
        var clock = new ManualTimeProvider();
        ConfigureWait(timeProvider: clock);
        var request = Request("wait=1");
        Guid id = default;
        var options = Options(sp => new ReadyPublisher(async (events, ct) =>
        {
            id = GetOperationId(events);
            var store = sp.GetRequiredService<IOperationStore>();
            if (outcome == "expired")
            {
                clock.Advance(TimeSpan.FromSeconds(2));
                await store.CleanupAsync(10, ct);
                return;
            }

            var claim = (await store.ClaimAsync(id, "worker", TimeSpan.FromMinutes(1), ct)).Claim.ThrowIfNull();
            var completion = outcome == "failed" ? OperationCompletion.Failed("private-code", "private diagnostics") : OperationCompletion.Cancelled();
            (await store.CompleteAsync(claim, completion, ct)).Should().NotBeNull();
        }), inactivityTimeout: TimeSpan.FromSeconds(1));

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(HttpStatusCode.Conflict);
        response.Response.Headers.GetValues("Operation-Location").Should().ContainSingle().Which.Should().Be($"/operations/{id:D}");
        response.Response.Headers.GetValues("Preference-Applied").Should().ContainSingle().Which.Should().Be("wait");
        var content = response.GetContent().ThrowIfNull();
        content.Should().NotContain("private");
        using var problem = JsonDocument.Parse(content);
        problem.RootElement.GetProperty("errorCode").GetString().Should().Be(errorCode);
    }

    [TestCase("disabled")]
    [TestCase("host-disabled")]
    [TestCase("store-in-transaction")]
    [TestCase("unit-of-work-unknown")]
    public void Wait_IsIgnoredUnlessEnabledAndAcceptanceIsSafe(string mode)
    {
        ConfigureWait(enabled: mode != "disabled", hostMaxWait: mode == "host-disabled" ? TimeSpan.Zero : null, unknownUnitOfWork: mode == "unit-of-work-unknown");
        var store = Test.Services.GetRequiredService<WaitStore>();
        store.TransactionActive = mode == "store-in-transaction";
        var request = Request("wait=1");
        var options = Options(_ => new ReadyPublisher((_, _) => Task.CompletedTask));

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(HttpStatusCode.Accepted);

        store.ReadCount.Should().Be(0);
        response.Response.Headers.Contains("Preference-Applied").Should().BeFalse();
        response.Response.Headers.Contains("Operation-Location").Should().BeTrue();
        response.Response.Headers.Vary.Contains("Prefer").Should().Be(mode is not ("disabled" or "host-disabled"));
    }

    [Test]
    public void Wait_DoesNotInspectAnUnknownDeferredPublisher()
    {
        ConfigureWait(operationMaxWait: TimeSpan.FromMilliseconds(150));
        var store = Test.Services.GetRequiredService<WaitStore>();
        var publisher = new DeferredPublisher();
        var request = Request("wait=1");
        var options = Options(_ => publisher);

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(HttpStatusCode.Accepted);

        publisher.HasBeenPublished.Should().BeFalse();
        publisher.Count.Should().Be(1);
        store.ReadCount.Should().BeGreaterThan(0);
        response.Response.Headers.GetValues("Preference-Applied").Should().ContainSingle().Which.Should().Be("wait");
        response.Response.Headers.Contains("Operation-Location").Should().BeTrue();
    }

    [TestCase("WAIT=1; purpose=\"a,b\"", true)]
    [TestCase("respond-async; example=\"a,b\", wait=1", true)]
    [TestCase("respond-async; example=\"a\\\",wait=40,still\", wait=1", true)]
    [TestCase("respond-async; example=\"a\\\",wait=40,still\", wait=0", false)]
    [TestCase("wait=999999999999999999999999", true)]
    [TestCase("wait=0, wait=1", false)]
    [TestCase("wait=bad, WAIT=1", false)]
    [TestCase("wait=-1", false)]
    [TestCase("wait=1.5", false)]
    [TestCase("respond-async", false)]
    public void Wait_ParsesPreferencesAndHonorsOnlyTheFirstWait(string preference, bool honored)
    {
        ConfigureWait();
        var request = Request(preference);
        var options = Options(sp => new ReadyPublisher(async (events, ct) =>
        {
            var store = sp.GetRequiredService<IOperationStore>();
            var claim = (await store.ClaimAsync(GetOperationId(events), "worker", TimeSpan.FromMinutes(1), ct)).Claim.ThrowIfNull();
            await store.CompleteAsync(claim, OperationCompletion.Succeeded(), ct);
        }));

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request)
            .Assert(honored ? HttpStatusCode.NoContent : HttpStatusCode.Accepted);

        response.Response.Headers.Contains("Preference-Applied").Should().Be(honored);
        response.Response.Headers.Vary.Should().Contain("Prefer");
    }

    [Test]
    public void Wait_ParsesMultiplePreferenceHeaderValues()
    {
        ConfigureWait();
        var request = Request(null);
        request.Headers["Prefer"] = new StringValues(["other=\"a,b\"", "WAIT=1"]);
        var options = Options(sp => new ReadyPublisher(async (events, ct) =>
        {
            var store = sp.GetRequiredService<IOperationStore>();
            var claim = (await store.ClaimAsync(GetOperationId(events), "worker", TimeSpan.FromMinutes(1), ct)).Claim.ThrowIfNull();
            await store.CompleteAsync(claim, OperationCompletion.Succeeded(), ct);
        }));

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(HttpStatusCode.NoContent);
        response.Response.Headers.GetValues("Preference-Applied").Should().ContainSingle().Which.Should().Be("wait");
    }

    [TestCase(250, 800)]
    [TestCase(800, 250)]
    public void Wait_UsesTheSmallerHostOrOperationCapAndPollsWithoutSpinning(int hostMilliseconds, int operationMilliseconds)
    {
        ConfigureWait(hostMaxWait: TimeSpan.FromMilliseconds(hostMilliseconds), operationMaxWait: TimeSpan.FromMilliseconds(operationMilliseconds));
        var store = Test.Services.GetRequiredService<WaitStore>();
        var request = Request("wait=3");
        var options = Options(_ => new ReadyPublisher((_, _) => Task.CompletedTask));
        var elapsed = System.Diagnostics.Stopwatch.StartNew();

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(HttpStatusCode.Accepted);
        elapsed.Stop();

        response.Response.Headers.GetValues("Preference-Applied").Should().ContainSingle().Which.Should().Be("wait");
        store.ReadCount.Should().BeGreaterThan(2).And.BeLessThan(50);
        elapsed.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(150)).And.BeLessThan(TimeSpan.FromMilliseconds(1500));
    }

    [Test]
    public void Wait_DoesNotPollAgainWhenTheNextIntervalExceedsTheBudget()
    {
        ConfigureWait(configure: o => o.WithPreferWait(maxWait: TimeSpan.FromMilliseconds(250), initialPollDelay: TimeSpan.FromSeconds(1)));
        var store = Test.Services.GetRequiredService<WaitStore>();
        var request = Request("wait=3");
        var options = Options(_ => new ReadyPublisher((_, _) => Task.CompletedTask));

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(HttpStatusCode.Accepted);

        response.Response.Headers.GetValues("Preference-Applied").Should().ContainSingle().Which.Should().Be("wait");
        store.ReadCount.Should().Be(1);
    }

    [Test]
    public void Wait_StopsACooperativeReadAtTheDeadline()
    {
        ConfigureWait(operationMaxWait: TimeSpan.FromMilliseconds(150));
        var store = Test.Services.GetRequiredService<WaitStore>();
        store.Read = async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return null;
        };
        var request = Request("wait=1");
        var options = Options(_ => new ReadyPublisher((_, _) => Task.CompletedTask));

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(HttpStatusCode.Accepted);

        store.ReadCount.Should().Be(1);
        response.Response.Headers.GetValues("Preference-Applied").Should().ContainSingle().Which.Should().Be("wait");
        response.Response.Headers.Contains("Operation-Location").Should().BeTrue();
    }

    [Test]
    public void Wait_IncludesPreparationTimeWithoutInterruptingAcceptance()
    {
        ConfigureWait(operationMaxWait: TimeSpan.FromMilliseconds(75));
        var store = Test.Services.GetRequiredService<WaitStore>();
        var published = false;
        var request = Request("wait=1");
        var options = CoreEx.AspNetCore.Publishing.WebApiPublishOptions.CreateWithValueFactory<Api.Entities.Person>(async (_, ct) =>
            {
                await Task.Delay(150, ct);
                return Result.Ok(new Api.Entities.Person { Id = "123" });
            })
            .WithOperationOptions(new() { OperationName = "person-wait" })
            .WithPublisher(_ => new ReadyPublisher((_, _) => { published = true; return Task.CompletedTask; }));

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(HttpStatusCode.Accepted);

        published.Should().BeTrue();
        store.ReadCount.Should().Be(0);
        response.Response.Headers.Contains("Preference-Applied").Should().BeFalse();
    }

    [Test]
    public async Task Wait_PropagatesRequestAbortWithoutCancelingAcceptedWork()
    {
        ConfigureWait();
        using var cancellation = new CancellationTokenSource();
        var store = Test.Services.GetRequiredService<WaitStore>();
        store.Read = async (_, ct) =>
        {
            cancellation.Cancel();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return null;
        };
        var request = Request("wait=1");
        request.HttpContext.RequestAborted = cancellation.Token;
        Guid id = default;
        var options = Options(_ => new ReadyPublisher((events, _) => { id = GetOperationId(events); return Task.CompletedTask; }));

        Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).AssertException<TaskCanceledException>();

        id.Should().NotBe(Guid.Empty);
        var retained = (await Test.Services.GetRequiredService<InMemoryOperationStore>().GetByIdAsync(id)).ThrowIfNull();
        retained.Status.Should().Be(CoreEx.Operations.OperationStatus.Accepted);
    }

    [Test]
    public void Wait_ReauthorizesPolledStateWithoutDisclosingARevokedOperation()
    {
        var authorizations = 0;
        ConfigureWait(configure: o => o.AuthorizeAsync = (_, _, _) => Task.FromResult(++authorizations == 1));
        var request = Request("wait=1");
        var options = Options(_ => new ReadyPublisher((_, _) => Task.CompletedTask));

        var response = Test.Type<TWebApi>().Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(HttpStatusCode.NotFound);

        authorizations.Should().Be(2);
        response.Response.Headers.Contains("Operation-Location").Should().BeFalse();
        response.Response.Headers.Contains("Preference-Applied").Should().BeFalse();
    }

    [TestCase("failure")]
    [TestCase("missing")]
    [TestCase("wrong-id")]
    [TestCase("transaction-state")]
    [TestCase("authorization")]
    public void Wait_ReportsObservationFailureAndRetainsAcceptedOperationLocation(string failure)
    {
        var authorizations = 0;
        ConfigureWait(configure: failure == "authorization"
            ? o => o.AuthorizeAsync = (_, _, _) => ++authorizations == 1 ? Task.FromResult(true) : throw new InvalidOperationException("private authorization failure")
            : null);

        var store = Test.Services.GetRequiredService<WaitStore>();
        store.ThrowTransactionState = failure == "transaction-state";
        store.Read = failure switch
        {
            "failure" => (_, _) => throw new InvalidOperationException("private observation failure"),
            "missing" => (_, _) => Task.FromResult<OperationState?>(null),
            "wrong-id" => async (id, ct) => (await store.Inner.GetByIdAsync(id, ct)).ThrowIfNull() with { OperationId = Guid.NewGuid() },
            _ => null
        };
        var request = Request("wait=1");
        Guid id = default;
        var options = Options(_ => new ReadyPublisher((events, _) => { id = GetOperationId(events); return Task.CompletedTask; }));

        var response = Test.Type<TWebApi>().ExpectLogContains("Observing an accepted operation failed.")
            .Run(w => w.PublishAsync(request, options)).ToHttpResponseMessageAssertor(request).Assert(HttpStatusCode.ServiceUnavailable);

        response.Response.Headers.GetValues("Operation-Location").Should().ContainSingle().Which.Should().Be($"/operations/{id:D}");
        response.Response.Headers.RetryAfter.Should().BeNull();
        response.GetContent().ThrowIfNull().Should().Contain("Check the operation location").And.NotContain("private");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Wait_DuplicateNeverRepublishesAndOnlyReturnsAnAlreadyFinishedResult(bool terminal)
    {
        ConfigureWait();
        var key = CoreEx.Entities.CompositeKey.Create("same-submission");
        var published = 0;
        var options = Options(_ => new ReadyPublisher((_, _) => { published++; return Task.CompletedTask; }), key);
        var firstRequest = Request(null);
        var first = Test.Type<TWebApi>().Run(w => w.PublishAsync(firstRequest, options)).ToHttpResponseMessageAssertor(firstRequest).Assert(HttpStatusCode.Accepted);
        using var status = JsonDocument.Parse(first.GetContent().ThrowIfNull());
        var id = status.RootElement.GetProperty("id").GetGuid();
        var store = Test.Services.GetRequiredService<WaitStore>();
        if (terminal)
        {
            var claim = (await store.ClaimAsync(id, "worker", TimeSpan.FromMinutes(1))).Claim.ThrowIfNull();
            await store.CompleteAsync(claim, OperationCompletion.Succeeded());
        }

        options.WithPublisher(_ => throw new InvalidOperationException("A duplicate must not resolve the publisher."));
        var duplicateRequest = Request("wait=1");
        var duplicate = Test.Type<TWebApi>().Run(w => w.PublishAsync(duplicateRequest, options)).ToHttpResponseMessageAssertor(duplicateRequest)
            .Assert(terminal ? HttpStatusCode.NoContent : HttpStatusCode.Accepted);

        published.Should().Be(1);
        store.ReadCount.Should().Be(0);
        duplicate.Response.Headers.Contains("Preference-Applied").Should().Be(terminal);
        duplicate.Response.Headers.GetValues("Operation-Location").Should().ContainSingle().Which.Should().Be($"/operations/{id:D}");
    }

    [Test]
    public void WaitConfiguration_RejectsInvalidDurations()
    {
        var options = new CoreEx.AspNetCore.Operations.OperationTypeOptions<Api.Entities.Person>();
        Action zero = () => options.WithPreferWait(maxWait: TimeSpan.Zero);
        Action subMillisecond = () => options.WithPreferWait(initialPollDelay: TimeSpan.FromTicks(1));
        Action reversed = () => options.WithPreferWait(initialPollDelay: TimeSpan.FromSeconds(2), maxPollDelay: TimeSpan.FromSeconds(1));
        Action tooLarge = () => options.WithPreferWait(maxWait: TimeSpan.FromDays(60));

        zero.Should().Throw<ArgumentOutOfRangeException>();
        subMillisecond.Should().Throw<ArgumentOutOfRangeException>();
        reversed.Should().Throw<ArgumentOutOfRangeException>();
        tooLarge.Should().Throw<ArgumentOutOfRangeException>();
    }

    private void ConfigureWait(bool enabled = true, TimeSpan? hostMaxWait = null, TimeSpan? operationMaxWait = null,
        Action<CoreEx.AspNetCore.Operations.OperationTypeOptions<Api.Entities.Person>>? configure = null, TimeProvider? timeProvider = null, bool unknownUnitOfWork = false)
    {
        Test.ConfigureServices(services =>
        {
            services.AddSingleton<InMemoryOperationStore>();
            services.AddSingleton<WaitStore>();
            services.AddSingleton<IOperationStore>(sp => sp.GetRequiredService<WaitStore>());
            services.AddExecutionContext((_, ec) => ec.User = new CoreEx.Security.AuthenticationUser { Type = CoreEx.Security.AuthenticationType.AccountUser, UserName = "bob" });
            services.AddCoreExOperations(o => o.MaxWait = hostMaxWait ?? TimeSpan.FromSeconds(10));
            services.AddCoreExOperationType<Api.Entities.Person>("person-wait", o =>
            {
                if (enabled)
                    o.WithPreferWait(operationMaxWait ?? TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(40));

                configure?.Invoke(o);
            });
            if (timeProvider is not null)
                services.AddSingleton(timeProvider);

            if (unknownUnitOfWork)
                services.AddScoped<CoreEx.Data.IUnitOfWork, UnreadyUnitOfWork>();

        });
    }

    private HttpRequest Request(string? preference)
    {
        var request = Test.CreateHttpRequest(HttpMethod.Post);
        if (preference is not null)
            request.Headers["Prefer"] = preference;

        return request;
    }

    private static CoreEx.AspNetCore.Publishing.WebApiPublishOptions<Api.Entities.Person> Options(
        Func<IServiceProvider, CoreEx.Events.Publishing.IEventPublisher> publisher, CoreEx.Entities.CompositeKey? key = null, TimeSpan? inactivityTimeout = null)
        => CoreEx.AspNetCore.Publishing.WebApiPublishOptions.Create(new Api.Entities.Person { Id = "123" })
            .WithOperationOptions(new() { OperationName = "person-wait", Key = key, InactivityTimeout = inactivityTimeout })
            .WithPublisher(publisher);

    private static Guid GetOperationId(CoreEx.Events.Publishing.DestinationEvent[] events)
        => Guid.Parse(events.Single().Event["operationid"] as string ?? throw new InvalidOperationException("The published command has no operation identifier."));

    private sealed class ReadyPublisher(Func<CoreEx.Events.Publishing.DestinationEvent[], CancellationToken, Task> publish) : CoreEx.Events.Publishing.NoOpEventPublisher
    {
        protected override Task OnPublishAsync(CoreEx.Events.Publishing.DestinationEvent[] events, CancellationToken cancellationToken = default) => publish(events, cancellationToken);
    }

    private sealed class DeferredPublisher : CoreEx.Events.Publishing.IEventPublisher
    {
        private readonly CoreEx.Events.Publishing.NoOpEventPublisher _inner = new();

        public bool HasBeenPublished => false;

        public bool IsEmpty => _inner.IsEmpty;

        public int Count => _inner.Count;

        public void Add(IEnumerable<CoreEx.Events.EventData> events) => _inner.Add(events);

        public void Add(string destination, IEnumerable<CoreEx.Events.EventData> events) => _inner.Add(destination, events);

        public void Add(string destination, IEnumerable<CloudNative.CloudEvents.CloudEvent> events) => _inner.Add(destination, events);

        public void Add(IEnumerable<CoreEx.Events.Publishing.DestinationEvent> events) => _inner.Add(events);

        public void Clear() => _inner.Clear();

        public void Reset() => _inner.Reset();

        public void Dequeue(int count) => _inner.Dequeue(count);

        public Task PublishAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task RollbackAsync(CancellationToken cancellationToken = default) => _inner.RollbackAsync(cancellationToken);

        public CoreEx.Events.Publishing.DestinationEvent[] GetEvents() => _inner.GetEvents();
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) => _now += duration;
    }

    private sealed class WaitStore(InMemoryOperationStore inner) : IOperationStore, CoreEx.Data.ITransactionState
    {
        private int _readCount;

        public InMemoryOperationStore Inner { get; } = inner;

        public bool TransactionActive { get; set; }

        public bool ThrowTransactionState { get; set; }

        public bool IsInTransaction => ThrowTransactionState ? throw new InvalidOperationException("private transaction-state failure") : TransactionActive;

        public int ReadCount => _readCount;

        public Func<Guid, CancellationToken, Task<OperationState?>>? Read { get; set; }

        public Task<OperationState?> GetByIdAsync(Guid operationId, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _readCount);
            return Read?.Invoke(operationId, cancellationToken) ?? Inner.GetByIdAsync(operationId, cancellationToken);
        }

        public Task<OperationState?> GetByKeyAsync(string operationName, CoreEx.Entities.CompositeKey key, CancellationToken cancellationToken = default) => Inner.GetByKeyAsync(operationName, key, cancellationToken);

        public Task<OperationCreateResult> CreateAsync(string operationName, CoreEx.Entities.CompositeKey key, string? initiatedBy = null, CancellationToken cancellationToken = default)
            => Inner.CreateAsync(operationName, key, initiatedBy, cancellationToken);

        public Task<OperationCreateResult> CreateAsync(string operationName, CoreEx.Entities.CompositeKey key, string? initiatedBy, OperationCreateOptions options, CancellationToken cancellationToken = default)
            => Inner.CreateAsync(operationName, key, initiatedBy, options, cancellationToken);

        public Task<OperationClaimResult> ClaimAsync(Guid operationId, string owner, TimeSpan duration, CancellationToken cancellationToken = default) => Inner.ClaimAsync(operationId, owner, duration, cancellationToken);

        public Task<OperationClaim?> RenewAsync(OperationClaim claim, TimeSpan duration, string? progress = null, CancellationToken cancellationToken = default) => Inner.RenewAsync(claim, duration, progress, cancellationToken);

        public Task<bool> ReleaseAsync(OperationClaim claim, string? errorCode = null, string? errorMessage = null, CancellationToken cancellationToken = default)
            => Inner.ReleaseAsync(claim, errorCode, errorMessage, cancellationToken);

        public Task<OperationState?> CompleteAsync(OperationClaim claim, OperationCompletion completion, CancellationToken cancellationToken = default) => Inner.CompleteAsync(claim, completion, cancellationToken);

        public Task<OperationState?> RequestCancelAsync(Guid operationId, CancellationToken cancellationToken = default) => Inner.RequestCancelAsync(operationId, cancellationToken);

        public Task<OperationCleanupResult> CleanupAsync(int maxCount, CancellationToken cancellationToken = default) => Inner.CleanupAsync(maxCount, cancellationToken);
    }

    private sealed class UnreadyUnitOfWork : CoreEx.Data.IUnitOfWork
    {
        public bool AreEventsSupported => false;

        public CoreEx.Events.Publishing.IEventQueue Events => throw new NotSupportedException();

        public Task TransactionAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken = default) => work(cancellationToken);

        public Task<T> TransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default) => work(cancellationToken);

        public Task TransactionAsync(CoreEx.Data.IDataArgs args, Func<CancellationToken, Task> work, CancellationToken cancellationToken = default) => work(cancellationToken);

        public Task<T> TransactionAsync<T>(CoreEx.Data.IDataArgs args, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default) => work(cancellationToken);

        public void SynchronizeETag<T>(CoreEx.Entities.CompositeKey key, T value) where T : CoreEx.Entities.IETag { }
    }

}
