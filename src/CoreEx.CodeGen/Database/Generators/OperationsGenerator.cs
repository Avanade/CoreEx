namespace CoreEx.CodeGen.Database.Generators;

/// <summary>Selects enabled operations migrations for the configured database provider.</summary>
public class OperationsGenerator : CodeGeneratorBase<Config.CodeGenConfig>
{
    /// <inheritdoc/>
    protected override IEnumerable<Config.CodeGenConfig> SelectGenConfig(Config.CodeGenConfig config) => config.Operations == true && config.Provider == config.GetRuntimeParameter<string>("targetProvider") ? [config] : [];
}
