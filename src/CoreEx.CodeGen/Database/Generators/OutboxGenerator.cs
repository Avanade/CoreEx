namespace CoreEx.CodeGen.Database.Generators;

/// <summary>Selects enabled outbox migrations and routines for the configured database provider.</summary>
public class OutboxGenerator : CodeGeneratorBase<Config.CodeGenConfig>
{
    /// <inheritdoc/>
    protected override IEnumerable<Config.CodeGenConfig> SelectGenConfig(Config.CodeGenConfig config) => config.Outbox == true && config.Provider == config.GetRuntimeParameter<string>("targetProvider") ? [config] : [];
}
