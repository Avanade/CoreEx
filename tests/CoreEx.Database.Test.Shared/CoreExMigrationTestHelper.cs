namespace CoreEx.Test.Unit.Operations;

/// <summary>Provides rendered CoreEx migration templates for database integration tests.</summary>
internal static class CoreExMigrationTestHelper
{
    /// <summary>Gets the SQL Server operations table migration batches for the specified <paramref name="schema"/> and <paramref name="table"/>.</summary>
    public static Task<string[]> GetSqlServerOperationsAsync(string schema, string table)
        => GetBatchesAsync("OperationsTable_sql.hbs", ("OperationsSchema", schema), ("OperationsName", table));

    /// <summary>Gets the PostgreSQL operations table migration batches for the specified <paramref name="schema"/> and <paramref name="table"/>.</summary>
    public static Task<string[]> GetPostgresOperationsAsync(string schema, string table)
        => GetBatchesAsync("OperationsTable_pgsql.hbs", ("OperationsSchema", schema), ("OperationsName", table));

    /// <summary>Gets the SQL Server outbox tables migration batches for the specified <paramref name="schema"/> and <paramref name="name"/>.</summary>
    public static Task<string[]> GetSqlServerOutboxAsync(string schema, string name = "Outbox")
        => GetBatchesAsync("OutboxTables_sql.hbs", ("OutboxSchema", schema), ("OutboxName", name));

    /// <summary>Gets the PostgreSQL outbox tables migration batches for the specified <paramref name="schema"/> and <paramref name="name"/>.</summary>
    public static Task<string[]> GetPostgresOutboxAsync(string schema, string name = "outbox")
        => GetBatchesAsync("OutboxTables_pgsql.hbs", ("OutboxSchema", schema), ("OutboxName", name));

    /// <summary>Reads and renders an embedded migration template, then splits it into executable batches.</summary>
    private static async Task<string[]> GetBatchesAsync(string fileName, params (string Key, string Value)[] parameters)
    {
        var assembly = typeof(CoreEx.CodeGen.Database.Config.CodeGenConfig).Assembly;
        var resourceName = assembly.GetManifestResourceNames().Single(name => name.EndsWith($".Database.Templates.{fileName}", StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resourceName) ?? throw new InvalidOperationException($"Missing resource {resourceName}."));
        var sql = await reader.ReadToEndAsync().ConfigureAwait(false);
        foreach (var (key, value) in parameters)
            sql = sql.Replace($"{{{{{key}}}}}", value, StringComparison.Ordinal);

        if (sql.Contains("{{", StringComparison.Ordinal))
            throw new InvalidOperationException($"Resource {resourceName} contains unreplaced template parameters.");

        // DbEx executes all batches on one connection; callers execute each batch independently, so a transaction spanning batches cannot be honored.
        sql = System.Text.RegularExpressions.Regex.Replace(sql, @"^\s*(BEGIN|COMMIT)\s+TRANSACTION\s*;?\s*$", string.Empty, System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return [.. System.Text.RegularExpressions.Regex.Split(sql, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase).Where(x => !string.IsNullOrWhiteSpace(x))];
    }

    /// <summary>Runs the DbEx migration console (<paramref name="consoleType"/>) with the specified <paramref name="arguments"/>.</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(Type consoleType, string outputDirectory, string connectionString, params string[] arguments)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            WorkingDirectory = outputDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        // The test output resolves some console dependencies from its shared framework.
        var testAssembly = typeof(CoreExMigrationTestHelper).Assembly.Location;
        startInfo.ArgumentList.Add("exec");
        startInfo.ArgumentList.Add("--runtimeconfig");
        startInfo.ArgumentList.Add(Path.ChangeExtension(testAssembly, ".runtimeconfig.json"));
        startInfo.ArgumentList.Add("--depsfile");
        startInfo.ArgumentList.Add(Path.ChangeExtension(testAssembly, ".deps.json"));
        startInfo.ArgumentList.Add(consoleType.Assembly.Location);
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add(outputDirectory);
        startInfo.ArgumentList.Add("-cs");
        startInfo.ArgumentList.Add(connectionString);

        using var process = System.Diagnostics.Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start dotnet.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }

            throw;
        }

        return (process.ExitCode, (await stdout.ConfigureAwait(false)) + (await stderr.ConfigureAwait(false)));
    }
}
