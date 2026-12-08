namespace CoreEx.Database.Outbox;

/// <summary>
/// Provides the base <see cref="IEventPublisher"/> to be used as a <see href="https://microservices.io/patterns/data/transactional-outbox.html">transactional outbox</see>.
/// </summary>
/// <param name="database">The <see cref="IDatabase"/>.</param>
/// <param name="destinationProvider">The optional <see cref="IDestinationProvider"/>.</param>
/// <param name="formatter">The optional <see cref="IEventFormatter"/>.</param>
/// <param name="logger">The optional <see cref="ILogger"/>.</param>
public abstract class DatabaseOutboxPublisherBase<TDatabase>(TDatabase database, IDestinationProvider? destinationProvider = null, IEventFormatter? formatter = null, ILogger<DatabaseOutboxPublisherBase<TDatabase>>? logger = null)
    : EventPublisherBase(destinationProvider, formatter, logger), IDatabaseBound where TDatabase : IDatabase
{
    /// <summary>
    /// Gets the underlying <typeparamref name="TDatabase"/>.
    /// </summary>
    protected TDatabase Database { get; } = database.ThrowIfNull();

    /// <inheritdoc/>
    IDatabase IDatabaseBound.Database => Database;

    /// <summary>
    /// Gets or sets the <see cref="SqlStatement"/> used to persist each event to the underlying outbox store.
    /// </summary>
    /// <remarks>Defaults to <see cref="SqlStatement.Indeterminate"/>.</remarks>
    public virtual SqlStatement Statement { get; set; } = SqlStatement.Indeterminate;

    /// <summary>
    /// Gets or sets the maximum number of statements to include in a single batch operation.
    /// </summary>
    /// <remarks><para>Defaults to '<c>10</c>'.</para>
    /// Increasing the batch size may improve performance by reducing the number of round trips; however, larger batches may require more memory and could result in a timeout or other resource-related issues.
    /// <para>This is only leveraged where the <see cref="Statement"/> is a <see cref="SqlStatement.CommandType"/> of <see cref="CommandType.StoredProcedure"/>; otherwise, they are executed individually.</para></remarks>
    public int StatementBatchSize { get; set => field = value.ThrowIfLessThanOrEqualToZero(); } = 10;

    /// <summary>
    /// Gets or sets the partition size to use when calculating the partition id for each event.
    /// </summary>
    /// <remarks>DI-registered publishers resolve this from <see cref="DatabaseOutboxConfiguration.PartitionSizeConfigurationKey"/>; the same key is used by relational relay hosts. Explicit per-instance settings outside DI must match that shared value.</remarks>
    public int PartitionSize { get; set; } = PartitionKey.DefaultPartitionSize;
}
