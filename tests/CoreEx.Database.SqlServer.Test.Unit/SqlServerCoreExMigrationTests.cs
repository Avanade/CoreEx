namespace CoreEx.Database.SqlServer.Test.Unit;

[TestFixture]
public class SqlServerCoreExMigrationTests : CoreExMigrationTestsBase
{
    protected override Type ConsoleType => typeof(CoreEx.Database.SqlServer.Test.Console.Program);
    protected override string Schema => "Test";
    protected override string Extension => "sql";

    protected override string GetConnectionString(string databaseName)
    {
        var configured = new ConfigurationBuilder().AddJsonFile("appsettings.unittest.json").Build().GetValue<string>("Aspire:Microsoft:Data:SqlClient:ConnectionString")
            ?? throw new InvalidOperationException("The SQL Server test connection string is missing.");

        return new SqlConnectionStringBuilder(configured) { InitialCatalog = databaseName, Pooling = false }.ConnectionString;
    }

    protected override async Task ExecuteScriptAsync(string connectionString, string script)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(script, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase).Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            await using var command = new SqlCommand(batch, connection);
            await command.ExecuteNonQueryAsync();
        }
    }

    protected override async Task VerifyTablesExistAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var table in new[] { "[Test].[Outbox]", "[Test].[OutboxLease]", $"[Test].[{SqlServerOperationStore.DefaultTableName}]" })
        {
            await using var command = new SqlCommand($"SELECT COUNT(*) FROM {table}", connection);
            Convert.ToInt64(await command.ExecuteScalarAsync()).Should().Be(0);
        }
    }

    [Test]
    public void Configuration_Probes_Application_Before_CoreEx()
    {
        var console = new SqlServerMigrationConsole("Data Source=127.0.0.1,1;Initial Catalog=Offline;User ID=offline;Password=offline;TrustServerCertificate=true;Connect Timeout=1")
            .Configure(c => CoreEx.Database.SqlServer.Test.Console.Program.ConfigureMigrationArgs(c.Args));

        console.Args.ProbeAssemblies.Take(2).Select(a => a.Assembly)
            .Should().Equal(ConsoleType.Assembly, typeof(CoreEx.CodeGen.Database.Config.CodeGenConfig).Assembly);
    }
}
