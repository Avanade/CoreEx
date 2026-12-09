namespace CoreEx.CodeGen.Files.Config;

/// <summary>Defines one JSON document metadata selector.</summary>
[CodeGenClass("JsonDocumentMetadata", Title = "JSON document metadata selector.", Description = "The `JsonDocumentMetadata` object defines the JSON document selector for one file-level `Metadata` record; the `path` is a JSON Pointer identifying the metadata object within the document.")]
[CodeGenCategory("Primary", Title = "JSON Pointer selector.")]
public class JsonDocumentMetadataConfig : ConfigBase<CodeGenConfig, MetadataConfig>
{
    /// <summary>Gets or sets the JSON Pointer selecting the metadata object.</summary>
    [JsonPropertyName("path")]
    [CodeGenProperty("Primary", Title = "JSON Pointer.", IsMandatory = true)]
    public string? Path { get; set; }

    /// <summary>Gets the configured JSON Pointer as a safe C# string literal.</summary>
    public string PathLiteral => OnRamp.Utility.CSharpSource.StringLiteral(Path!);

    /// <inheritdoc/>
    protected override Task PrepareAsync()
    {
        RejectUnknownProperties();
        Path = RequireText(nameof(Path), Path);
        return Task.CompletedTask;
    }
}
