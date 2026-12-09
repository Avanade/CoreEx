namespace CoreEx.CodeGen.Database.Config;

/// <summary>Extends DbEx database generation with CoreEx relational infrastructure.</summary>
[CodeGenClass("CodeGeneration", Title = "CoreEx database-driven code-generation.", Description = "The `CodeGeneration` object defines the root of the `dbex.yaml` configuration; it extends the DbEx configuration with the CoreEx relational outbox and asynchronous operations provisioning switches. Register the CoreEx generators with `AddCoreExAssemblies<Program>()`.")]
[CodeGenCategory("Outbox", Title = "Transactional outbox provisioning.")]
[CodeGenCategory("Operations", Title = "Asynchronous operation-store provisioning.")]
public class CodeGenConfig : DbEx.CodeGen.Config.CodeGenConfig
{
    /// <summary>Gets or sets whether to provision the transactional outbox tables and routines.</summary>
    [JsonPropertyName("outbox")]
    [CodeGenProperty("Outbox", Title = "Provision the transactional outbox tables and routines.")]
    public bool? Outbox { get; set; }

    /// <summary>Gets or sets the schema used by outbox tables and routines.</summary>
    [JsonPropertyName("outboxSchema")]
    [CodeGenProperty("Outbox", Title = "Outbox schema.", Description = "Defaults to the root `schema` value.")]
    public string? OutboxSchema { get; set; }

    /// <summary>Gets or sets the outbox table and routine base name.</summary>
    [JsonPropertyName("outboxName")]
    [CodeGenProperty("Outbox", Title = "Outbox base name.", Description = "Defaults to `Outbox` for SQL Server and `outbox` for PostgreSQL.")]
    public string? OutboxName { get; set; }

    /// <summary>Gets or sets whether to provision the asynchronous operations table.</summary>
    [JsonPropertyName("operations")]
    [CodeGenProperty("Operations", Title = "Provision the asynchronous operations table.")]
    public bool? Operations { get; set; }

    /// <summary>Gets or sets the schema used by the operations table.</summary>
    [JsonPropertyName("operationsSchema")]
    [CodeGenProperty("Operations", Title = "Operations schema.", Description = "Defaults to the root `schema` value.")]
    public string? OperationsSchema { get; set; }

    /// <summary>Gets or sets the asynchronous operations table name.</summary>
    [JsonPropertyName("operationsName")]
    [CodeGenProperty("Operations", Title = "Operations table name.", Description = "Defaults to `Operation` for SQL Server and `operation` for PostgreSQL.")]
    public string? OperationsName { get; set; }

    /// <summary>Gets the timestamp used to create migration filenames during this generation run.</summary>
    [JsonIgnore]
    public string MigrationTimestamp { get; private set; } = string.Empty;

    /// <summary>Gets the database provider name.</summary>
    public string Provider => Migrator.Provider;

    /// <inheritdoc/>
    protected override async Task PrepareAsync()
    {
        await base.PrepareAsync().ConfigureAwait(false);

        MigrationTimestamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        Outbox ??= false;
        Operations ??= false;
        if (Outbox != true && Operations != true)
            return;

        if (Provider is not ("SqlServer" or "Postgres"))
            throw new CodeGenException(this, nameof(Outbox), $"Provider '{Provider}' does not support CoreEx relational infrastructure generation.");

        ValidateIdentifier(Schema, nameof(Schema));

        if (Outbox == true)
        {
            OutboxSchema ??= Schema;
            ValidateIdentifier(OutboxSchema, nameof(OutboxSchema));
            OutboxName ??= Provider == "Postgres" ? "outbox" : "Outbox";
            ValidateIdentifier(OutboxName, nameof(OutboxName));
        }

        if (Operations == true)
        {
            OperationsSchema ??= Schema;
            ValidateIdentifier(OperationsSchema, nameof(OperationsSchema));
            OperationsName ??= Provider == "Postgres" ? "operation" : "Operation";
            ValidateIdentifier(OperationsName, nameof(OperationsName));
        }
    }

    /// <summary>Rejects identifiers that cannot safely appear in quoted SQL.</summary>
    private void ValidateIdentifier([NotNull] string? value, string property)
    {
        if (value is null || !Regex.IsMatch(value, @"\A[\p{L}_][\p{L}\p{Nd}_]*\z", RegexOptions.CultureInvariant))
            throw new CodeGenException(this, property, "Use a SQL identifier starting with a letter or underscore, followed by letters, digits or underscores.");
    }
}
