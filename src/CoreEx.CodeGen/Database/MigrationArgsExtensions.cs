namespace CoreEx.CodeGen.Database;

/// <summary>Provides CoreEx database code-generation extensions for DbEx migration arguments.</summary>
public static class MigrationArgsExtensions
{
    /// <summary>Adds the CoreEx assemblies that supply database code-generation resources to the assemblies probed by the specified migration arguments.</summary>
    /// <param name="args">The migration arguments.</param>
    /// <returns>The <paramref name="args"/>.</returns>
    /// <remarks>The set of CoreEx assemblies registered is an implementation detail and may change between releases; this registers generator resources only, while <c>dbex.yaml</c> remains the feature switch. Register the application assembly afterwards (or use <see cref="AddCoreExAssemblies{TProgram}(MigrationArgs)"/>) so that its resources take precedence.</remarks>
    public static MigrationArgs AddCoreExAssemblies(this MigrationArgs args) => args.AddAssembly<Config.CodeGenConfig>();

    /// <summary>Adds the CoreEx assemblies (see <see cref="AddCoreExAssemblies(MigrationArgs)"/>) followed by the application assembly containing <typeparamref name="TProgram"/>.</summary>
    /// <typeparam name="TProgram">A type within the application assembly; typically <c>Program</c>.</typeparam>
    /// <param name="args">The migration arguments.</param>
    /// <returns>The <paramref name="args"/>.</returns>
    /// <remarks>DbEx probes assemblies in reverse registration order, so the most recently registered assembly wins. The application assembly is registered last so that its embedded resources take precedence over the CoreEx resources. Any assembly added after this call (for example, a further <c>AddAssembly&lt;TOther&gt;()</c>) takes precedence over <typeparamref name="TProgram"/>; use <see cref="AddCoreExAssemblies(MigrationArgs)"/> followed by explicit <c>AddAssembly</c> calls where a different order is required.</remarks>
    public static MigrationArgs AddCoreExAssemblies<TProgram>(this MigrationArgs args) => args.AddCoreExAssemblies().AddAssembly<TProgram>();
}
