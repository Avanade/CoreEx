namespace CoreEx.CodeGen.Test.Unit;

[TestFixture]
[NonParallelizable]
public class DatabaseGenerationTests
{
    private string _directory = null!;
    private string _originalDirectory = null!;
    private readonly List<CodeGenArtefact> _artefacts = [];
    private readonly RecordingLogger _logger = new();

    [SetUp]
    public void SetUp()
    {
        _originalDirectory = Environment.CurrentDirectory;
        _directory = Path.Combine(Path.GetTempPath(), "CoreEx.DatabaseCodeGen." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_directory, "Infrastructure"));
        Environment.CurrentDirectory = _directory;
        _artefacts.Clear();
        _logger.Output.Clear();
    }

    [Test]
    public void CoreExEfModelTemplatesAreEmbeddedInCodeGenAssembly()
    {
        var resources = typeof(Database.Config.CodeGenConfig).Assembly.GetManifestResourceNames();
        resources.Should().ContainSingle(resource => resource.EndsWith(".Database.Templates.EfModel_cs.hbs", StringComparison.Ordinal));
        resources.Should().ContainSingle(resource => resource.EndsWith(".Database.Templates.EfModelBuilder_cs.hbs", StringComparison.Ordinal));
    }

    [TearDown]
    public void TearDown()
    {
        Environment.CurrentDirectory = _originalDirectory;
        Directory.Delete(_directory, true);
    }

    [TestCase("SqlServer", "spOutboxEnqueue.g.sql", "[Demo].[Outbox]", "[Demo].[OutboxLease]", "*-coreex-create-outbox-tables.sql")]
    [TestCase("Postgres", "fn_outbox_enqueue.g.pgsql", "\"Demo\".\"outbox\"", "\"Demo\".\"outbox_lease\"", "*-coreex-create-outbox-tables.pgsql")]
    public async Task OutboxYamlGeneratesRoutineAndOneTimeMigration(string provider, string enqueue, string table, string lease, string migrationPattern)
    {
        Configure("outbox: true\n");
        using var migrator = Migrator(provider);

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        _artefacts.Should().HaveCount(7).And.OnlyContain(a => a.Outcome == CodeGenOutcome.Created);
        var migration = _artefacts.Single(a => a.FullPath.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        Path.GetFileName(migration.FullPath).Should().Match(migrationPattern);
        var migrationSql = File.ReadAllText(migration.FullPath);
        migrationSql.Should().Contain(table).And.Contain(lease);
        migrationSql.Should().Contain(provider == "Postgres" ? "CREATE TABLE IF NOT EXISTS" : "OBJECT_ID");

        var routineFiles = _artefacts.Where(a => !ReferenceEquals(a, migration)).Select(a => a.FullPath).ToArray();
        routineFiles.Should().HaveCount(6);
        routineFiles.Should().Contain(path => Path.GetFileName(path) == enqueue);

        _artefacts.Clear();
        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        _artefacts.Should().HaveCount(7);
        _artefacts.Should().ContainSingle(a => a.Outcome == CodeGenOutcome.GenOnceSkipped);
        _artefacts.Where(a => a.FullPath.Contains($"{Path.DirectorySeparatorChar}Schema{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Should().OnlyContain(a => a.Outcome == CodeGenOutcome.NotChanged);
    }

    [TestCase("SqlServer", "*-coreex-create-operations-table.sql", "[Demo].[Operation]")]
    [TestCase("Postgres", "*-coreex-create-operations-table.pgsql", "\"Demo\".\"operation\"")]
    public async Task OperationsYamlGeneratesOneTimeMigration(string provider, string migrationPattern, string table)
    {
        Configure("operations: true\n");
        using var migrator = Migrator(provider);

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        _artefacts.Should().ContainSingle(a => a.Outcome == CodeGenOutcome.Created);
        var migration = _artefacts.Single();
        Path.GetFileName(migration.FullPath).Should().Match(migrationPattern);
        File.ReadAllText(migration.FullPath).Should().Contain(table);
    }

    [TestCase("SqlServer", "Orders", "[Orders].")]
    [TestCase("SqlServer", "Shopping", "[Shopping].")]
    [TestCase("Postgres", "Products", "\"products\".")]
    public async Task InferredDomainSchemaIsUsedByCoreExMigrationsAndRoutines(string provider, string domain, string schemaPrefix)
    {
        var projectName = $"Contoso.{domain}.Database";
        var path = Write(Path.Combine(projectName, "dbex.yaml"), "dotNetDataProjectPath: ../Infrastructure\noutbox: true\noperations: true\n");
        Environment.CurrentDirectory = Path.GetDirectoryName(path)!;
        using var migrator = Migrator(provider);
        migrator.Args.OutputDirectory = new(Environment.CurrentDirectory);

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        _artefacts.Should().HaveCount(8);
        foreach (var artefact in _artefacts)
            File.ReadAllText(artefact.FullPath).Should().Contain(schemaPrefix);
    }

    [TestCase("SqlServer", "[Demo].[LegacyOperation]")]
    [TestCase("Postgres", "\"Demo\".\"LegacyOperation\"")]
    public async Task OperationsNameIsUsedByMigration(string provider, string table)
    {
        Configure("operations: true\noperationsName: LegacyOperation\n");
        using var migrator = Migrator(provider);

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        File.ReadAllText(_artefacts.Single().FullPath).Should().Contain(table);
    }

    [TestCase("SqlServer", "outboxSchema: CoreEx\n", "[CoreEx].[Outbox]")]
    [TestCase("Postgres", "outboxSchema: CoreEx\n", "\"CoreEx\".\"outbox\"")]
    public async Task OutboxSchemaIsUsedByMigrationAndRoutines(string provider, string setting, string table)
    {
        Configure("outbox: true\n" + setting);
        using var migrator = Migrator(provider);

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        string.Concat(_artefacts.Select(a => File.Exists(a.FullPath) ? File.ReadAllText(a.FullPath) : string.Empty)).Should().Contain(table);
    }

    [TestCase("SqlServer", "operationsSchema: CoreEx\n", "[CoreEx].[Operation]")]
    [TestCase("Postgres", "operationsSchema: CoreEx\n", "\"CoreEx\".\"operation\"")]
    public async Task OperationsSchemaIsUsedByMigration(string provider, string setting, string table)
    {
        Configure("operations: true\n" + setting);
        using var migrator = Migrator(provider);

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        File.ReadAllText(_artefacts.Single().FullPath).Should().Contain(table);
    }

    [TestCase("SqlServer", "outboxName: LegacyOutbox\n", "[Demo].[LegacyOutbox]")]
    [TestCase("Postgres", "outboxName: Outbox\n", "\"Demo\".\"Outbox\"")]
    public async Task OutboxNameIsUsedByMigrationAndRoutines(string provider, string setting, string table)
    {
        Configure("outbox: true\n" + setting);
        using var migrator = Migrator(provider);

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        string.Concat(_artefacts.Select(a => File.Exists(a.FullPath) ? File.ReadAllText(a.FullPath) : string.Empty)).Should().Contain(table);
    }

    [TestCase("outboxName: Bad]Name")]
    [TestCase("operationsName: Bad-Name")]
    [TestCase("outboxSchema: Bad-Name")]
    [TestCase("operationsSchema: Bad-Name")]
    public async Task InvalidIdentifiersFailBeforeGenerating(string property)
    {
        var enabled = property.StartsWith("outbox", StringComparison.Ordinal) ? "outbox: true\n" : "operations: true\n";
        Configure(enabled + property + "\n");
        using var migrator = Migrator("SqlServer");

        (await Run(migrator)).Should().BeFalse();
        _logger.Output.ToString().Should().Contain("Use a SQL identifier");
        _artefacts.Should().BeEmpty();
    }

    [TestCase("SqlServer")]
    [TestCase("Postgres")]
    public async Task DisabledCoreExFeaturesRetainGenericProviderGenerators(string provider)
    {
        Configure("outbox: false\noperations: false\n");
        using var migrator = Migrator(provider);

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        _artefacts.Should().BeEmpty();

        var args = new CodeGeneratorArgs { OutputDirectory = new(_directory), ScriptFileName = "Database.yaml" };
        args.Assemblies.Add(typeof(Database.Config.CodeGenConfig).Assembly);
        args.Assemblies.Add(provider == "SqlServer" ? typeof(DbEx.SqlServer.Migration.SqlServerMigration).Assembly : typeof(DbEx.Postgres.Migration.PostgresMigration).Assembly);
        args.Assemblies.Add(typeof(DbEx.CodeGen.Config.CodeGenConfig).Assembly);
        var generator = await CodeGenerator.CreateAsync(args);
        var generators = generator.Scripts.Generators ?? throw new InvalidOperationException("The merged script has no generators.");
        generators.Count(g => g.Type == "DbEx.CodeGen.Generators.EfModelGenerator, DbEx").Should().Be(1);
        generators.Count(g => g.Type == "DbEx.CodeGen.Generators.EfModelBuilderGenerator, DbEx").Should().Be(1);
    }

    [TestCase("SqlServer")]
    [TestCase("Postgres")]
    public async Task LocalTemplatesAndInheritedScriptsKeepPrecedence(string provider)
    {
        Configure("outbox: true\n");
        Write(Path.Combine("Scripts", "Database.yaml"), """
            configType: CoreEx.CodeGen.Database.Config.CodeGenConfig, CoreEx.CodeGen
            inherits:
            - Database.yaml
            generators: []
            """);

        Write(Path.Combine("Templates", provider == "SqlServer" ? "SpOutboxEnqueue_sql.hbs" : "FnOutboxEnqueue_pgsql.hbs"), "-- local override\n");
        using var migrator = Migrator(provider);

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        _artefacts.Should().HaveCount(7);
        var enqueue = _artefacts.Single(a => a.Script.Template!.Contains("OutboxEnqueue", StringComparison.Ordinal));
        File.ReadAllText(enqueue.FullPath).Should().Be("-- local override\n");
    }

    [Test]
    public async Task LocalScriptWithoutInheritanceReplacesThePipeline()
    {
        Configure("outbox: true\n");
        Write(Path.Combine("Scripts", "Database.yaml"), """
            configType: CoreEx.CodeGen.Database.Config.CodeGenConfig, CoreEx.CodeGen
            generators: []
            """);

        using var migrator = Migrator("SqlServer");

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        _artefacts.Should().BeEmpty();
    }

    [TestCase("SqlServer", "20260101-000001-create-demo-outbox-tables.sql")]
    [TestCase("Postgres", "20260101-000001-create-demo-outbox-tables.pgsql")]
    public async Task NewCoreExMigrationUsesDistinctConventionAlongsideLegacyName(string provider, string legacyFile)
    {
        Configure("outbox: true\n");
        var legacyPath = Write(Path.Combine("Migrations", legacyFile), "-- existing consumer migration\n");
        using var migrator = Migrator(provider);

        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        _artefacts.Should().ContainSingle(a => a.FullPath.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && a.FullPath != legacyPath && a.Outcome == CodeGenOutcome.Created);

        File.ReadAllText(legacyPath).Should().Be("-- existing consumer migration\n");
    }

    [Test]
    public async Task MigrateStopsAfterCodeGenCreatesUnappliedMigration()
    {
        Configure("outbox: true\n");
        using var migrator = Migrator("SqlServer", MigrationCommand.Migrate);

        (await Run(migrator)).Should().BeFalse();
        _logger.Output.ToString().Should().Contain("Rebuild the project").And.Contain("new migration script(s)");
        _artefacts.Should().Contain(a => a.Outcome == CodeGenOutcome.Created && a.FullPath.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

        _artefacts.Clear();
        (await Run(migrator)).Should().BeTrue(_logger.Output.ToString());
        _artefacts.Should().ContainSingle(a => a.Outcome == CodeGenOutcome.GenOnceSkipped);
    }

    private void Configure(string yaml) => Write("dbex.yaml", "domain: Demo\nschema: Demo\ndotNetDataProjectPath: ./Infrastructure\n" + yaml);

    private string Write(string relative, string content)
    {
        var path = Path.Combine(_directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private DatabaseMigrationBase Migrator(string provider, MigrationCommand command = MigrationCommand.CodeGen)
    {
        var args = new MigrationArgs(command, provider == "SqlServer" ? "Server=localhost;Database=offline;Integrated Security=true" : "Host=localhost;Database=offline")
        {
            OutputDirectory = new(_directory),
            Logger = _logger,
            ArtefactProcessed = _artefacts.Add
        };
        args.AddCoreExAssemblies<DatabaseGenerationTests>();
        return provider == "SqlServer" ? new SqlMigration(args) : new PgMigration(args);
    }

    private static Task<bool> Run(DatabaseMigrationBase migration) => migration switch
    {
        SqlMigration sql => sql.Run(),
        PgMigration pg => pg.Run(),
        _ => throw new InvalidOperationException()
    };

    private sealed class SqlMigration(MigrationArgs args) : DbEx.SqlServer.Migration.SqlServerMigration(args)
    {
        public override IDatabase Database { get; } = new SchemaDatabase();
        public async Task<bool> Run()
        {
            PreExecutionInitialization();
            return (await DatabaseCodeGenAsync()).Success;
        }
    }

    private sealed class PgMigration(MigrationArgs args) : DbEx.Postgres.Migration.PostgresMigration(args)
    {
        public override IDatabase Database { get; } = new SchemaDatabase();
        public async Task<bool> Run()
        {
            PreExecutionInitialization();
            return (await DatabaseCodeGenAsync()).Success;
        }
    }

    private sealed class SchemaDatabase : IDatabase
    {
        public List<DbEx.DbSchema.DbTableSchema> Tables { get; } = [];
        public System.Data.Common.DbProviderFactory Provider => throw new NotSupportedException();
        public System.Data.Common.DbConnection GetConnection() => throw new NotSupportedException();
        public Task<System.Data.Common.DbConnection> GetConnectionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public DatabaseCommand StoredProcedure(string storedProcedure) => throw new NotSupportedException();
        public DatabaseCommand SqlStatement(string sqlStatement) => throw new NotSupportedException();
        public Task<List<DbEx.DbSchema.DbTableSchema>> SelectSchemaAsync(DatabaseMigrationBase migration, CancellationToken cancellationToken = default) => Task.FromResult(Tables);
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingLogger : ILogger
    {
        public StringBuilder Output { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Output.AppendLine(formatter(state, exception));
    }
}
