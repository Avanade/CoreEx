namespace CoreEx.Events;

public partial class EventData : IJsonOnDeserialized
{
    private JsonElement? _jsonData;
    private bool _hasJsonData;
    private byte[]? _jsonDataBase64;
    private string? _jsonDataContentType;
    private Dictionary<string, object?>? _jsonAttributes;

    /// <summary>
    /// Gets or sets the <see cref="Data"/> JSON representation where it is JSON; written as raw JSON rather than Base64 for readability.
    /// </summary>
    [JsonInclude]
    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private JsonElement? JsonData
    {
        get => TryGetJsonData(out var element) ? element : null;
        set
        {
            _jsonData = value;
            _hasJsonData = true;
        }
    }

    /// <summary>
    /// Gets or sets the <see cref="Data"/> Base64 representation where it is empty, opaque, non-JSON or invalid JSON.
    /// </summary>
    [JsonInclude]
    [JsonPropertyName("dataBase64")]
    private byte[]? JsonDataBase64
    {
        get => Data is null || TryGetJsonData(out _) ? null : Data.ToArray();
        set => _jsonDataBase64 = value;
    }

    /// <summary>
    /// Gets or sets the <see cref="Data"/> <see cref="BinaryData.MediaType"/>.
    /// </summary>
    [JsonInclude]
    [JsonPropertyName("dataContentType")]
    private string? JsonDataContentType
    {
        get => Data?.MediaType;
        set => _jsonDataContentType = value;
    }

    /// <summary>
    /// Gets or sets the publishable <see cref="Attributes"/>; those with an underscore ('<c>_</c>') prefix are excluded.
    /// </summary>
    [JsonInclude]
    [JsonPropertyName("attributes")]
    [JsonPropertyOrder(1)]
    private Dictionary<string, object?>? JsonAttributes
    {
        get
        {
            var attributes = Attributes.Where(x => !x.Key.StartsWith('_')).OrderBy(x => x.Key, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.Value);
            return attributes.Count == 0 ? null : attributes;
        }

        set => _jsonAttributes = value;
    }

    /// <summary>
    /// Reconstructs the <see cref="Data"/> and <see cref="Attributes"/> once all JSON properties have been read, as their order is not guaranteed.
    /// </summary>
    /// <remarks>Attribute values are restored as their CloudEvents-compatible primitive (<see cref="string"/>, <see cref="bool"/>, <see cref="int"/> or <see cref="long"/>); any other JSON value remains a <see cref="JsonElement"/>.</remarks>
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (_hasJsonData)
            Data = BinaryData.FromString(_jsonData?.GetRawText() ?? "null").WithMediaType(_jsonDataContentType);
        else if (_jsonDataBase64 is not null)
            Data = BinaryData.FromBytes(_jsonDataBase64, _jsonDataContentType);

        if (_jsonAttributes is not null)
        {
            foreach (var kvp in _jsonAttributes)
            {
                Attributes[kvp.Key] = kvp.Value is JsonElement element ? ConvertAttributeValue(element) : kvp.Value;
            }
        }

        _jsonData = null;
        _hasJsonData = false;
        _jsonDataBase64 = null;
        _jsonDataContentType = null;
        _jsonAttributes = null;
    }

    /// <summary>
    /// Gets the <see cref="Data"/> as a <see cref="JsonElement"/> where it is non-empty, non-opaque, valid JSON with a JSON (or unspecified) media type.
    /// </summary>
    private bool TryGetJsonData(out JsonElement element)
    {
        element = default;
        if (Data is null || Data.IsEmpty || IsDataOpaque || !IsJsonMediaType(Data.MediaType))
            return false;

        try
        {
            using var document = JsonDocument.Parse(Data.ToMemory());
            element = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Indicates whether the media type is unspecified, <c>application/json</c> or a <c>+json</c> structured syntax suffix.
    /// </summary>
    private static bool IsJsonMediaType(string? mediaType)
    {
        if (string.IsNullOrEmpty(mediaType))
            return true;

        var type = mediaType.Split(';', 2)[0].Trim();
        return type.Equals(MediaTypeNames.Application.Json, StringComparison.OrdinalIgnoreCase) || type.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Converts a deserialized attribute <see cref="JsonElement"/> to its CloudEvents-compatible primitive where possible.
    /// </summary>
    private static object? ConvertAttributeValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => element.GetString(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number when element.TryGetInt32(out var i) => i,
        JsonValueKind.Number when element.TryGetInt64(out var l) => l,
        _ => element.Clone()
    };
}
