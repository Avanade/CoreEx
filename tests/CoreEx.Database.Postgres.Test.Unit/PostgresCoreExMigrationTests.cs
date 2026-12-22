namespace CoreEx.Database.Postgres.Test.Unit;

[TestFixture]
public class PostgresCoreExMigrationTests : CoreExMigrationTestsBase
{
    protected override Type ConsoleType => typeof(CoreEx.Database.Postgres.Test.Console.Program);
    protected override string Schema => "test";
    protected override string Extension => "pgsql";

    protected override string GetConnectionString(string databaseName)
    {
        var configured = new ConfigurationBuilder().AddJsonFile("appsettings.unittest.json").Build().GetValue<string>("Aspire:Npgsql:ConnectionString")
            ?? throw new InvalidOperationException("The PostgreSQL test connection string is missing.");

        return new NpgsqlConnectionStringBuilder(configured) { Database = databaseName, Pooling = false }.ConnectionString;
    }

    protected override async Task ExecuteScriptAsync(string connectionString, string script)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(script, connection);
        await command.ExecuteNonQueryAsync();
    }

    protected override async Task VerifyTablesExistAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var table in new[] { "\"test\".\"outbox\"", "\"test\".\"outbox_lease\"", $"\"test\".\"{PostgresOperationStore.DefaultTableName}\"" })
        {
            await using var command = new NpgsqlCommand($"SELECT COUNT(*) FROM {table}", connection);
            Convert.ToInt64(await command.ExecuteScalarAsync()).Should().Be(0);
        }
    }

    [Test]
    public void Configuration_Probes_Application_Before_CoreEx()
    {
        var console = new PostgresMigrationConsole("Host=127.0.0.1;Port=1;Database=offline;Username=offline;Password=offline;Timeout=1;Pooling=false")
            .Configure(c => CoreEx.Database.Postgres.Test.Console.Program.ConfigureMigrationArgs(c.Args));

        console.Args.ProbeAssemblies.Take(2).Select(a => a.Assembly)
            .Should().Equal(ConsoleType.Assembly, typeof(CoreEx.CodeGen.Database.Config.CodeGenConfig).Assembly);
    }
}
