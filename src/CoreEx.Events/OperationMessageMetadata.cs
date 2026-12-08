namespace CoreEx.Events;

/// <summary>
/// Identifies the reserved tracked-operation envelope attributes.
/// </summary>
internal static class OperationMessageMetadata
{
    /// <summary>
    /// Indicates whether the name is reserved for tracked operation metadata.
    /// </summary>
    internal static bool IsName(string name) => name.Equals("operationid", StringComparison.OrdinalIgnoreCase)
        || name.Equals("operationname", StringComparison.OrdinalIgnoreCase)
        || name.Equals("operationstartby", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Indicates whether any reserved metadata is present on the event.
    /// </summary>
    internal static bool HasAny(EventData @event) => @event.Attributes.Keys.Any(IsName);

    /// <summary>
    /// Indicates whether any reserved metadata is present on the envelope.
    /// </summary>
    internal static bool HasAny(CloudEvent cloudEvent) => cloudEvent.GetPopulatedAttributes().Any(x => IsName(x.Key.Name));

    /// <summary>
    /// Verifies that conversion retained all reserved metadata without changing its values.
    /// </summary>
    internal static bool Matches(CloudEvent cloudEvent, EventData @event)
    {
        var attributes = cloudEvent.GetPopulatedAttributes().Where(x => IsName(x.Key.Name)).ToArray();
        return attributes.Length == @event.Attributes.Keys.Count(IsName)
            && attributes.All(x => @event.Attributes.TryGetValue(x.Key.Name, out var value) && Equals(value, x.Value));
    }
}
