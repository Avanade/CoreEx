namespace CoreEx.Test.Unit.Operations;

/// <summary>
/// Verifies the CoreEx.CodeGen <c>dbex.yaml</c>-driven outbox and operations generation through the DbEx migration console against a real database.
/// </summary>
/// <remarks>DbEx rejects newly generated migrations until they are embedded by a rebuild. After verifying that guard, this test executes the table migrations directly to exercise idempotence and deploys the routines through DbEx.</remarks>
public abstract class CoreExMigrationTestsBase
{
    protected abstract Type ConsoleType { get; }
    protected abstract string Schema { get; }
    protected abstract string Extension { get; }
    protected abstract string GetConnectionString(string databaseName);
    protected abstract Task ExecuteScriptAsync(string connectionString, string script);
    protected abstract Task VerifyTablesExistAsync(string connectionString);

    [Test]
    public async Task Generated_Migrations_And_Routines_Apply_To_Database()
    {
        var directory = Directory.CreateTempSubdirectory("coreex-migration-");
        Directory.CreateDirectory(Path.Combine(directory.FullName, "Infrastructure"));
        await File.WriteAllTextAsync(Path.Combine(directory.FullName, "dbex.yaml"), $"domain: CoreEx.Migration\nschema: {Schema}\ndotNetDataProjectPath: ./Infrastructure\noutbox: true\noperations: true\n");
        var connectionString = GetConnectionString($"coreex_mig_{Guid.NewGuid():N}");
        var created = false;
        try
        {
            var (createExitCode, createOutput) = await CoreExMigrationTestHelper.RunAsync(ConsoleType, directory.FullName, connectionString, "create");
            createExitCode.Should().Be(0, "the isolated test database should be created: {0}", createOutput);
            created = true;

            var (migrateExitCode, migrateOutput) = await CoreExMigrationTestHelper.RunAsync(ConsoleType, directory.FullName, connectionString, "migrate");
            migrateExitCode.Should().Be(0, "the embedded console migrations should apply: {0}", migrateOutput);

            var (repeatExitCode, repeatOutput) = await CoreExMigrationTestHelper.RunAsync(ConsoleType, directory.FullName, connectionString, "migrate");
            repeatExitCode.Should().Be(0, "the journal should prevent reapplying the embedded migrations: {0}", repeatOutput);
            repeatOutput.Should().Contain("No new scripts found to execute");

            var (codeGenExitCode, codeGenOutput) = await CoreExMigrationTestHelper.RunAsync(ConsoleType, directory.FullName, connectionString, "codegen");
            codeGenExitCode.Should().Be(0, "the CoreEx generators should run: {0}", codeGenOutput);

            var migrations = Directory.GetFiles(Path.Combine(directory.FullName, "Migrations"), $"*.{Extension}").Order(StringComparer.Ordinal).ToArray();
            migrations.Select(Path.GetFileName).Should().HaveCount(2)
                .And.ContainSingle(f => f!.EndsWith($"-coreex-create-outbox-tables.{Extension}", StringComparison.Ordinal))
                .And.ContainSingle(f => f!.EndsWith($"-coreex-create-operations-table.{Extension}", StringComparison.Ordinal));

            var routines = Directory.GetFiles(Path.Combine(directory.FullName, "Schema"), $"*.g.{Extension}", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
            routines.Should().HaveCount(6, "the outbox routines should be generated: {0}", codeGenOutput);

            var (repeatCodeGenExitCode, repeatCodeGenOutput) = await CoreExMigrationTestHelper.RunAsync(ConsoleType, directory.FullName, connectionString, "codegen");
            repeatCodeGenExitCode.Should().Be(0, "regeneration should succeed: {0}", repeatCodeGenOutput);
            Directory.GetFiles(Path.Combine(directory.FullName, "Migrations"), $"*.{Extension}").Order(StringComparer.Ordinal).Should().Equal(migrations, "migrations are generated once");

            var (unembeddedExitCode, unembeddedOutput) = await CoreExMigrationTestHelper.RunAsync(ConsoleType, directory.FullName, connectionString, "migrate");
            unembeddedExitCode.Should().NotBe(0, "migrate must fail before applying scripts when generated migrations have not been embedded: {0}", unembeddedOutput);
            unembeddedOutput.Should().Contain("are not embedded and will not be applied").And.Contain("Rebuild the project");
            foreach (var migration in migrations)
                unembeddedOutput.Should().Contain(migration);

            // Each migration is executed twice to prove it is safely re-runnable.
            foreach (var migration in migrations.Concat(migrations))
                await ExecuteScriptAsync(connectionString, await File.ReadAllTextAsync(migration));

            await VerifyTablesExistAsync(connectionString);

            var (schemaExitCode, schemaOutput) = await CoreExMigrationTestHelper.RunAsync(ConsoleType, directory.FullName, connectionString, "schema");
            schemaExitCode.Should().Be(0, "DbEx should deploy the generated outbox routines: {0}", schemaOutput);
            foreach (var routine in routines)
                schemaOutput.Should().Contain(Path.GetFileName(routine));

            var (repeatSchemaExitCode, repeatSchemaOutput) = await CoreExMigrationTestHelper.RunAsync(ConsoleType, directory.FullName, connectionString, "schema");
            repeatSchemaExitCode.Should().Be(0, "unchanged schema deployment should succeed: {0}", repeatSchemaOutput);
            repeatSchemaOutput.Should().Contain("Schema unchanged; skipped.");
        }
        finally
        {
            try
            {
                if (created)
                {
                    var (exitCode, output) = await CoreExMigrationTestHelper.RunAsync(ConsoleType, directory.FullName, connectionString, "drop", "--accept-prompts");
                    if (exitCode != 0)
                        throw new InvalidOperationException($"The isolated test database could not be dropped: {output}");
                }
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        }
    }
}
