namespace CoreEx.Operations.Test.Host;

/// <summary>Exercises rollback and broker redelivery over the real subscriber pipeline.</summary>
[Subscribe("proof.command.submit")]
public sealed class ProofSubscriber(PostgresDatabase database, IUnitOfWork unitOfWork, IOperationStore store, ProofAttemptScope scope, ProofAttemptJournal journal, IConfiguration configuration) : SubscribedBase<ProofCommand>
{
    /// <inheritdoc/>
    protected override async Task<Result> OnReceiveAsync(ProofCommand value, EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken = default)
    {
        if (unitOfWork is not IDatabaseUnitOfWork dbUnitOfWork || !ReferenceEquals(dbUnitOfWork.Database, database) || database.CurrentTransaction is null)
            throw new InvalidOperationException("The proof handler is not using the tracked business transaction.");

        var state = await store.GetByIdAsync(Guid.Parse(@event.OperationId.ThrowIfNull()), cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The proof operation disappeared.");

        var deliveryAttempt = journal.Add(value.Id, args.AttemptCount, scope.Id, state.Progress);

        var runId = configuration["Proof:RunId"].ThrowIfNull();
        await database.Statement($"INSERT INTO \"operation_proof_{runId}\".\"business\" (id) VALUES (@Id)")
            .Param("Id", value.Id, DbType.Guid).NonQueryAsync(cancellationToken).ConfigureAwait(false);

        unitOfWork.Events.Add(EventData.CreateEventWith(value, "completed").WithTitle("proof.work.completed").WithSource(new Uri("urn:proof")).WithKey(value.Id.ToString("D")));

        if (deliveryAttempt == 1)
        {
            await args.SetOperationProgressAsync("first attempt", cancellationToken).ConfigureAwait(false);
            args.SetOperationResultLocation(new Uri("/not-the-result", UriKind.Relative));
            return new EventSubscriberRetryException("The proof deliberately retries after writing.");
        }

        await args.SetOperationProgressAsync("completed", cancellationToken).ConfigureAwait(false);
        return args.SetOperationResultLocation(new Uri($"/api/results/{value.Id:D}", UriKind.Relative));
    }
}
