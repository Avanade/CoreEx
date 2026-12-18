namespace app-name.Test.Unit;

/// <summary>Provides the host entry point for the unit test configuration.</summary>
public class EntryPoint
{
    /// <summary>Configure the minimum services required for the unit tests.</summary>
    public static void ConfigureApplication(IHostApplicationBuilder builder)
    {
        // Configure the minimum services required for the unit tests.
        builder.Services.AddExecutionContext();
        builder.Services.AddMemoryCache();
// #if refdata-enabled
        builder.Services.AddReferenceDataOrchestrator<ReferenceDataProviderDecorator>();

// #if implement-none-data
        // No Database project exists, so the unit tests own their reference data seed.
        var jdr = JsonDataReader.ParseYaml<EntryPoint>("ref-data.seed.yaml", JsonDataReaderOptions.CreateForReferenceData(JsonPropertyNamingConvention.CamelCase));
// #elif implement-cosmos
        // Reuse the "real" database configured reference data.
        var jdr = JsonDataReader.ParseYaml<app-name.Database.Program>("ref-data.seed.yaml", JsonDataReaderOptions.CreateForReferenceData(JsonPropertyNamingConvention.CamelCase));
// #else
        // Reuse the "real" database configured reference data.
        var jdr = JsonDataReader.ParseYaml<app-name.Database.Program>("ref-data.seed.yaml", JsonDataReaderOptions.CreateForReferenceData(JsonPropertyNamingConvention.SnakeCase));
// #endif
        builder.Services.AddSingleton(new ReferenceDataProviderDecorator(jdr));
// #endif
    }
// #if refdata-enabled

    /// <summary>Provides a decorator for the <see cref="ReferenceDataProvider"/> to use JSON data for unit tests.</summary>
    public class ReferenceDataProviderDecorator(JsonDataReader jdr) : ReferenceDataProvider(Mock.Of<IReferenceDataRepository>())
    {
        public override Task<IReferenceDataCollection> GetAsync(Type type, CancellationToken cancellationToken = default) => type switch
        {
            // Add a case per reference data type a validator under test needs. '{RefData}' is the contract type and
// #if (implement-cosmos || implement-none-data)
            // '{RefData}Collection' its collection; 'ref-data.$^Type' is the key into the seed data (container id, then the type discriminator group).
            //_ when type == typeof(ref-data-name) => Task.FromResult((IReferenceDataCollection)jdr.Deserialize<ref-data-nameCollection>("ref-data.$^Type")!),
// #else
            // '{RefData}Collection' its collection; 'schema.$^table' is the appropriately-cased key into the seed data.
            //_ when type == typeof(ref-data-name) => Task.FromResult((IReferenceDataCollection)jdr.Deserialize<ref-data-nameCollection>("schema.$^table")!),
// #endif
            _ => throw new InvalidOperationException($"Type {type.FullName} is not a known {nameof(IReferenceData)}.")
        };
    }
// #endif
}
