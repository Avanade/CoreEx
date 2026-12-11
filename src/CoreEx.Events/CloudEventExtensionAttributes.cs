namespace CoreEx.Events;

/// <summary>
/// Defines the typed <see cref="CloudEvent"/> extension attributes understood by CoreEx, and the CoreEx reserved attribute-name rules.
/// </summary>
/// <remarks>Registering these when creating or decoding a <see cref="CloudEvent"/> ensures their values retain their CloudEvents type (rather than defaulting to <see cref="string"/>).</remarks>
public static class CloudEventExtensionAttributes
{
    private static readonly string[] _defaultMappedAttributeNames = ["tenantid", "dataschemaversion", "authtype", "authid", "replyto", "replypartitionkey", "messagetype", "partitionkey", "correlationid", "causationid", "traceparent", "tracestate", "baggage"];

    /// <summary>
    /// Gets the standard CloudEvents <c>dataref</c> (claim-check) extension attribute name.
    /// </summary>
    /// <remarks>See <see href="https://github.com/cloudevents/spec/blob/main/cloudevents/extensions/dataref.md"/>.</remarks>
    public const string DataRefName = "dataref";

    /// <summary>
    /// Gets the CoreEx Boolean native-representation marker extension attribute name.
    /// </summary>
    public const string NativeName = "coreexisdatanative";

    /// <summary>
    /// Gets the <c>dataref</c> extension attribute definition.
    /// </summary>
    internal static CloudEventAttribute DataRef { get; } = CloudEventAttribute.CreateExtension(DataRefName, CloudEventAttributeType.UriReference);

    /// <summary>
    /// Gets the native-representation marker extension attribute definition.
    /// </summary>
    internal static CloudEventAttribute Native { get; } = CloudEventAttribute.CreateExtension(NativeName, CloudEventAttributeType.Boolean);

    /// <summary>
    /// Gets all extension attribute definitions to register when creating or decoding a CoreEx <see cref="CloudEvent"/>.
    /// </summary>
    internal static IReadOnlyList<CloudEventAttribute> All { get; } = [Native, DataRef];

    /// <summary>
    /// Creates a new <see cref="CloudEvent"/> with <see cref="All"/> extension attributes registered.
    /// </summary>
    internal static CloudEvent CreateCloudEvent() => new(All);

    /// <summary>
    /// Determines whether a name is reserved for CoreEx-owned (<c>coreex</c>-prefixed) extensions.
    /// </summary>
    internal static bool IsReserved(string name) => name.StartsWith("coreex", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Determines whether an extension name is a standard CoreEx-mapped attribute name.
    /// </summary>
    internal static bool IsDefaultMappedAttributeName(string name) => _defaultMappedAttributeNames.Contains(name, StringComparer.OrdinalIgnoreCase);
}
