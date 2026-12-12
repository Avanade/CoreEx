namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Represents the terminal outcome of a command reply.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EventReplyOutcome
{
    /// <summary>
    /// The command completed successfully.
    /// </summary>
    Succeeded,

    /// <summary>
    /// The command completed with a terminal failure.
    /// </summary>
    Failed
}
