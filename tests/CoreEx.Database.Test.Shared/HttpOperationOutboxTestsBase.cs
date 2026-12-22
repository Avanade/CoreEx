namespace CoreEx.Test.Unit.Operations;

public abstract class HttpOperationOutboxTestsBase
{
    protected sealed class OutboxControl
    {
        public bool FailAfterInsert { get; set; }
        public int FlushCount { get; set; }
        public TaskCompletionSource<Guid>? Enqueued { get; set; }
    }

    protected sealed record Submission(string Value);

    protected abstract ServiceProvider CreateProvider(OutboxControl control, bool withUnitOfWork = true);
    protected abstract CoreEx.Database.IDatabase GetDatabase(IServiceProvider services);
    protected abstract Task<(int Operations, int Events, string? Event)> ReadPersistedAsync();
    protected abstract void AssertSameDatabase(IServiceProvider services);

    [Test]
    public async Task HttpAcceptance_CommitsOnceAndRollsBackOperationAndRealOutboxTogether()
    {
        var control = new OutboxControl();
        using var provider = CreateProvider(control);
        var key = CoreEx.Entities.CompositeKey.Create("committed-submission");
        var first = await AcceptAsync(provider, key);
        first.Status.Should().Be(202);
        var firstId = first.Id ?? throw new InvalidOperationException("The accepted operation has no identifier.");
        var persisted = await ReadPersistedAsync();
        persisted.Operations.Should().Be(1);
        persisted.Events.Should().Be(1);
        using (var json = System.Text.Json.JsonDocument.Parse(persisted.Event.ThrowIfNull()))
        {
            json.RootElement.GetProperty("operationid").GetString().Should().Be(firstId.ToString("D"));
            json.RootElement.GetProperty("operationname").GetString().Should().Be("proof-submit");
        }

        var duplicate = await AcceptAsync(provider, key);
        duplicate.Status.Should().Be(202);
        duplicate.Id.Should().Be(firstId);
        control.FlushCount.Should().Be(1);
        persisted = await ReadPersistedAsync();
        persisted.Operations.Should().Be(1);
        persisted.Events.Should().Be(1);

        var rollbackKey = CoreEx.Entities.CompositeKey.Create("rolled-back-submission");
        control.FailAfterInsert = true;
        Func<Task> fail = async () => await AcceptAsync(provider, rollbackKey);
        await fail.Should().ThrowAsync<InvalidOperationException>().WithMessage("Injected failure after outbox insert.");
        control.FlushCount.Should().Be(2);
        persisted = await ReadPersistedAsync();
        persisted.Operations.Should().Be(1);
        persisted.Events.Should().Be(1);

        control.FailAfterInsert = false;
        var retried = await AcceptAsync(provider, rollbackKey, explicitPublisher: true);
        retried.Status.Should().Be(202);
        retried.Id.Should().NotBeNull().And.NotBe(firstId);
        control.FlushCount.Should().Be(3);
        persisted = await ReadPersistedAsync();
        persisted.Operations.Should().Be(2);
        persisted.Events.Should().Be(2);
    }

    [Test]
    public async Task HttpWait_ObservesCommittedCompletionButSkipsPendingTransactions()
    {
        var control = new OutboxControl { Enqueued = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var provider = CreateProvider(control);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var rootTask = AcceptAsync(provider, CoreEx.Entities.CompositeKey.Create("root-wait"), preference: "wait=10");
        var id = await control.Enqueued.Task.WaitAsync(timeout.Token);

        using (var workerScope = provider.CreateScope())
        {
            CoreEx.ExecutionContext.SetCurrent(new CoreEx.ExecutionContext { ServiceProvider = workerScope.ServiceProvider });
            try
            {
                var store = workerScope.ServiceProvider.GetRequiredService<IOperationStore>();
                OperationClaim? claim;
                do
                {
                    claim = (await store.ClaimAsync(id, "worker", TimeSpan.FromMinutes(1), timeout.Token)).Claim;
                    if (claim is null)
                        await Task.Delay(20, timeout.Token);
                }
                while (claim is null);

                (await store.CompleteAsync(claim, OperationCompletion.Succeeded(), timeout.Token)).Should().NotBeNull();
            }
            finally
            {
                CoreEx.ExecutionContext.Reset();
            }
        }

        var root = await rootTask;
        root.Status.Should().Be(204);
        root.Id.Should().Be(id);
        root.PreferenceApplied.Should().Be("wait");
        control.FlushCount.Should().Be(1);
        var committed = await ReadPersistedAsync();
        committed.Operations.Should().Be(1);
        committed.Events.Should().Be(1);

        using (var scope = provider.CreateScope())
        {
            var services = scope.ServiceProvider;
            var database = GetDatabase(services);
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();
            Func<Task> nestedWork = () => unitOfWork.TransactionAsync(async _ =>
            {
                ((CoreEx.Data.ITransactionState)database).IsInTransaction.Should().BeTrue();
                ((CoreEx.Data.ITransactionState)unitOfWork).IsInTransaction.Should().BeTrue();
                var nested = await AcceptAsync(services, CoreEx.Entities.CompositeKey.Create("nested-wait"), preference: "wait=10");
                nested.Status.Should().Be(202);
                nested.PreferenceApplied.Should().BeEmpty();
                database.CurrentTransaction.Should().NotBeNull();
                unitOfWork.Events.Count.Should().Be(1);
                control.FlushCount.Should().Be(1);
                throw new InvalidOperationException("Roll back the outer transaction.");
            });

            await nestedWork.Should().ThrowAsync<InvalidOperationException>().WithMessage("Roll back the outer transaction.");
        }

        var afterNestedRollback = await ReadPersistedAsync();
        afterNestedRollback.Operations.Should().Be(committed.Operations);
        afterNestedRollback.Events.Should().Be(committed.Events);

        using var manualProvider = CreateProvider(control, withUnitOfWork: false);
        using (var scope = manualProvider.CreateScope())
        {
            var services = scope.ServiceProvider;
            var database = GetDatabase(services);
            await using var transaction = await (await database.GetConnectionAsync()).BeginTransactionAsync();
            database.UseTransaction(transaction);
            try
            {
                services.GetService<IUnitOfWork>().Should().BeNull();
                var manual = await AcceptAsync(services, CoreEx.Entities.CompositeKey.Create("manual-wait"), preference: "wait=10");
                manual.Status.Should().Be(202);
                manual.PreferenceApplied.Should().BeEmpty();
                database.CurrentTransaction.Should().BeSameAs(transaction);
                control.FlushCount.Should().Be(2);
                await transaction.RollbackAsync();
            }
            finally
            {
                database.UseTransaction(null);
            }
        }

        var afterManualRollback = await ReadPersistedAsync();
        afterManualRollback.Operations.Should().Be(committed.Operations);
        afterManualRollback.Events.Should().Be(committed.Events);
    }

    protected static void ConfigureCommon(IServiceCollection services)
    {
        services.AddLogging();
        services.AddSingleton<IHostSettings>(new HostSettings { SolutionName = "Proof", DomainName = "Proof", EnvironmentName = "Test" });
        services.AddCoreExOperations().AddCoreExOperationType<Submission>("proof-submit", o => o.WithPreferWait(initialPollDelay: TimeSpan.FromMilliseconds(20), maxPollDelay: TimeSpan.FromMilliseconds(100)));
    }

    protected static async Task<string> ReadResourceAsync(string suffix)
    {
        var assembly = typeof(HttpOperationOutboxTestsBase).Assembly;
        var name = assembly.GetManifestResourceNames().Single(x => x.EndsWith(suffix, StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name).ThrowIfNull());
        return await reader.ReadToEndAsync();
    }

    private async Task<(int Status, Guid? Id, string PreferenceApplied)> AcceptAsync(ServiceProvider provider, CoreEx.Entities.CompositeKey key, bool explicitPublisher = false, string? preference = null)
    {
        using var scope = provider.CreateScope();
        return await AcceptAsync(scope.ServiceProvider, key, explicitPublisher, preference);
    }

    private async Task<(int Status, Guid? Id, string PreferenceApplied)> AcceptAsync(IServiceProvider services, CoreEx.Entities.CompositeKey key, bool explicitPublisher = false, string? preference = null)
    {
        AssertSameDatabase(services);
        var ec = new CoreEx.ExecutionContext
        {
            ServiceProvider = services,
            User = new CoreEx.Security.AuthenticationUser { Type = CoreEx.Security.AuthenticationType.AccountUser, UserName = "owner" }
        };
        CoreEx.ExecutionContext.SetCurrent(ec);
        try
        {
            var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
            context.Request.Method = Microsoft.AspNetCore.Http.HttpMethods.Post;
            context.Request.Scheme = "http";
            context.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost");
            if (preference is not null)
                context.Request.Headers["Prefer"] = preference;

            var webApi = new CoreEx.AspNetCore.Http.WebApi(executionContext: ec);
            var options = CoreEx.AspNetCore.Publishing.WebApiPublishOptions.Create(new Submission("proof"))
                .WithOperationOptions(new CoreEx.AspNetCore.Publishing.WebApiPublishOperationOptions { Key = key })
                .WithEvent(message => message.WithKey("proof-partition"));

            if (explicitPublisher)
                options.WithPublisher(sp => sp.GetRequiredService<CoreEx.Events.Publishing.IEventPublisher>());

            var result = await webApi.PublishAsync(context.Request, options);
            var status = ((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)result).StatusCode ?? 0;
            Guid? id;
            if (status == 202)
            {
                var content = ((Microsoft.AspNetCore.Http.HttpResults.ContentHttpResult)result).ResponseContent.ThrowIfNull();
                using var json = System.Text.Json.JsonDocument.Parse(content);
                id = json.RootElement.GetProperty("id").GetGuid();
            }
            else
            {
                var location = context.Response.Headers["Operation-Location"].ToString();
                id = Guid.Parse(location[(location.LastIndexOf('/') + 1)..]);
            }

            return (status, id, context.Response.Headers["Preference-Applied"].ToString());
        }
        finally
        {
            CoreEx.ExecutionContext.Reset();
        }
    }
}
