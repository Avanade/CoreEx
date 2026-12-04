namespace CoreEx.Database.SqlServer.Test.Unit;

[TestFixture, NonParallelizable]
public sealed class SqlServerDatabaseOperationSubscriberTests : DatabaseOperationSubscriberTestsBase
{
    private readonly string _schema = $"SubscriberProof_{Guid.NewGuid():N}";
    private string _connectionString = null!;
    private bool _schemaCreated;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _connectionString = new ConfigurationBuilder().AddJsonFile("appsettings.unittest.json").Build().GetValue<string>("Aspire:Microsoft:Data:SqlClient:ConnectionString").ThrowIfNull();
        await ExecuteAsync($"CREATE SCHEMA [{_schema}]");
        _schemaCreated = true;
        var operations = await OperationScriptTestHelper.ExportAsync(typeof(CoreEx.Database.SqlServer.Test.Console.Program), OperationScriptTestHelper.SqlServerOfflineConnection, _schema, "Operation");
        await ExecuteAsync(operations);
        await ExecuteAsync((await ReadResourceAsync("OutboxTables.sql")).Replace("Shopping", _schema, StringComparison.Ordinal));
        await ExecuteAsync((await ReadResourceAsync("OutboxEnqueue.sql")).Replace("Shopping", _schema, StringComparison.Ordinal));
        await ExecuteAsync($"CREATE TABLE [{_schema}].[Business] ([Id] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY)");
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        if (_schemaCreated)
            await ExecuteAsync($"DROP PROCEDURE IF EXISTS [{_schema}].[spOutboxEnqueue]; DROP TABLE IF EXISTS [{_schema}].[Business]; DROP TABLE IF EXISTS [{_schema}].[Outbox]; DROP TABLE IF EXISTS [{_schema}].[OutboxLease]; DROP TABLE IF EXISTS [{_schema}].[Operation]; DROP SCHEMA [{_schema}];");
    }

    protected override string BusinessInsertSql => $"INSERT INTO [{_schema}].[Business] ([Id]) VALUES (@Id)";
    protected override string BusinessCountSql => $"SELECT COUNT(*) FROM [{_schema}].[Business] WHERE [Id] = @Id";
    protected override string OutboxCountSql => $"SELECT COUNT(*) FROM [{_schema}].[Outbox] WHERE [Destination] = @Destination";

    protected override ServiceProvider CreateProvider(FixtureOptions options)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostSettings>(new HostSettings { SolutionName = "Proof", DomainName = options.DomainName, EnvironmentName = "Test" });
        services.AddScoped(_ => new SqlConnection(_connectionString));
        services.AddScoped(sp => new SqlServerDatabase(sp.GetRequiredService<SqlConnection>()));
        services.AddScoped<IDatabase>(sp => sp.GetRequiredService<SqlServerDatabase>());
        services.AddScoped(_ => new AlternateDatabase(_connectionString));
        services.AddSqlServerOperationStore(schema: _schema);
        services.AddScoped<IEventPublisher>(sp => new ProofOutbox(options.MisbindOutbox ? sp.GetRequiredService<AlternateDatabase>().Database : sp.GetRequiredService<SqlServerDatabase>(), sp.GetRequiredService<IHostSettings>(), options, _schema));
        services.AddSqlServerUnitOfWork();
        services.AddScoped(sp => new ProofDbContext(sp.GetRequiredService<SqlServerDatabase>()));
        services.AddScoped(sp => new EfDb<ProofDbContext>(sp.GetRequiredService<ProofDbContext>()));
        return services.BuildServiceProvider();
    }

    protected override void BreakStore(IServiceProvider services) => services.GetRequiredService<SqlServerOperationStore>().Schema = "missing_subscriber_proof";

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
        await ef.DbContext.Database.ExecuteSqlRawAsync(BusinessInsertSql, [new SqlParameter("Id", id)], cancellationToken);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class AlternateDatabase : IDisposable
    {
        private readonly SqlConnection _connection;

        public AlternateDatabase(string connectionString)
        {
            _connection = new SqlConnection(connectionString);
            Database = new SqlServerDatabase(_connection);
        }

        public SqlServerDatabase Database { get; }
        public void Dispose() { Database.Dispose(); _connection.Dispose(); }
    }

    private sealed class ProofDbContext(SqlServerDatabase database) : DbContext, IEfDbContext
    {
        public IDatabase BaseDatabase { get; } = database;
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseSqlServer(BaseDatabase.Connection, contextOwnsConnection: false);
    }

    private sealed class ProofOutbox : CoreEx.Database.SqlServer.Outbox.SqlServerOutboxPublisher
    {
        private readonly FixtureOptions _options;

        public ProofOutbox(SqlServerDatabase database, IHostSettings settings, FixtureOptions options, string schema) : base(database, formatter: new EventFormatter(settings))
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
