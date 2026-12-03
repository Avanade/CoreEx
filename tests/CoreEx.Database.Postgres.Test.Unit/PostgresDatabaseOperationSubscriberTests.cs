namespace CoreEx.Database.Postgres.Test.Unit;

[TestFixture, NonParallelizable]
public sealed class PostgresDatabaseOperationSubscriberTests : DatabaseOperationSubscriberTestsBase
{
    private readonly string _schema = $"subscriber_proof_{Guid.NewGuid():N}";
    private NpgsqlDataSource _dataSource = null!;
    private bool _schemaCreated;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        var connectionString = new ConfigurationBuilder().AddJsonFile("appsettings.unittest.json").Build().GetValue<string>("Aspire:Npgsql:ConnectionString").ThrowIfNull();
        _dataSource = NpgsqlDataSource.Create(connectionString);
        await ExecuteAsync($"CREATE SCHEMA \"{_schema}\"");
        _schemaCreated = true;
        var operations = await OperationScriptTestHelper.ExportAsync(typeof(CoreEx.Database.Postgres.Test.Console.Program), OperationScriptTestHelper.PostgresOfflineConnection, _schema, "operation");
        await ExecuteAsync(operations);
        await ExecuteAsync((await ReadResourceAsync("OutboxTables.pgsql")).Replace("products", _schema, StringComparison.Ordinal));
        await ExecuteAsync((await ReadResourceAsync("OutboxEnqueue.pgsql")).Replace("products", _schema, StringComparison.Ordinal));
        await ExecuteAsync($"CREATE TABLE \"{_schema}\".\"business\" (id uuid PRIMARY KEY)");
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        try
        {
            if (_schemaCreated)
                await ExecuteAsync($"DROP SCHEMA \"{_schema}\" CASCADE");
        }
        finally
        {
            if (_dataSource is not null)
                await _dataSource.DisposeAsync();
        }
    }

    protected override string BusinessInsertSql => $"INSERT INTO \"{_schema}\".\"business\" (id) VALUES (@Id)";
    protected override string BusinessCountSql => $"SELECT COUNT(*)::int FROM \"{_schema}\".\"business\" WHERE id = @Id";
    protected override string OutboxCountSql => $"SELECT COUNT(*)::int FROM \"{_schema}\".\"outbox\" WHERE \"destination\" = @Destination";

    protected override ServiceProvider CreateProvider(FixtureOptions options)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostSettings>(new HostSettings { SolutionName = "Proof", DomainName = options.DomainName, EnvironmentName = "Test" });
        services.AddSingleton(_dataSource);
        services.AddScoped(_ => new PostgresDatabase(_dataSource));
        services.AddScoped<IDatabase>(sp => sp.GetRequiredService<PostgresDatabase>());
        services.AddScoped(_ => new AlternateDatabase(_dataSource));
        services.AddPostgresOperationStore(schema: _schema);
        services.AddScoped<IEventPublisher>(sp => new ProofOutbox(options.MisbindOutbox ? sp.GetRequiredService<AlternateDatabase>().Database : sp.GetRequiredService<PostgresDatabase>(), sp.GetRequiredService<IHostSettings>(), options, _schema));
        services.AddPostgresUnitOfWork();
        services.AddScoped(sp => new ProofDbContext(sp.GetRequiredService<PostgresDatabase>()));
        services.AddScoped(sp => new EfDb<ProofDbContext>(sp.GetRequiredService<ProofDbContext>()));
        return services.BuildServiceProvider();
    }

    protected override void BreakStore(IServiceProvider services) => services.GetRequiredService<PostgresOperationStore>().Schema = "missing_subscriber_proof";

    protected override void PrepareAttempt(IServiceProvider services, FixtureOptions options)
    {
        if (options.UseEf)
            _ = services.GetRequiredService<EfDb<ProofDbContext>>();
    }

    protected override async Task WriteBusinessAsync(IServiceProvider services, FixtureOptions options, Guid id, CancellationToken cancellationToken)
    {
        var database = services.GetRequiredService<IDatabase>();
        if (!options.UseEf)
        {
            await database.Statement(BusinessInsertSql).Param("Id", id).NonQueryAsync(cancellationToken);
            return;
        }

        var ef = services.GetRequiredService<EfDb<ProofDbContext>>();
        ef.DbContext.Database.CurrentTransaction.ThrowIfNull().GetDbTransaction().Should().BeSameAs(database.CurrentTransaction);
        await ef.DbContext.Database.ExecuteSqlRawAsync(BusinessInsertSql, [new NpgsqlParameter("Id", id)], cancellationToken);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await _dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class AlternateDatabase(NpgsqlDataSource dataSource) : IDisposable
    {
        public PostgresDatabase Database { get; } = new(dataSource);
        public void Dispose() => Database.Dispose();
    }

    private sealed class ProofDbContext(PostgresDatabase database) : DbContext, IEfDbContext
    {
        public IDatabase BaseDatabase { get; } = database;
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseNpgsql(BaseDatabase.Connection, contextOwnsConnection: false);
    }

    private sealed class ProofOutbox : CoreEx.Database.Postgres.Outbox.PostgresOutboxPublisher
    {
        private readonly FixtureOptions _options;

        public ProofOutbox(PostgresDatabase database, IHostSettings settings, FixtureOptions options, string schema) : base(database, formatter: new EventFormatter(settings))
        {
            _options = options;
            SetStatementByConvention(schema);
        }

        protected override async Task OnPublishAsync(DestinationEvent[] events, CancellationToken cancellationToken = default)
        {
            await base.OnPublishAsync(events, cancellationToken);
            if (_options.FailOutboxAfterInsert)
                throw new InvalidOperationException("Injected failure after outbox insert.");
        }
    }
}
