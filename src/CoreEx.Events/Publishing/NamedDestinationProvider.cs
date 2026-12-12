namespace CoreEx.Events.Publishing;

/// <summary>
/// Provides an <see cref="IDestinationProvider"/> that publishes <see cref="MessageType.Event"/> messages to a single shared <see cref="Destination"/> (i.e. topic), and <see cref="MessageType.Command"/> messages to a destination (i.e. queue) specific to the target <see cref="EventData.DomainName"/>.
/// </summary>
/// <remarks>
/// <para>Events are fire-and-forget and intended for any interested subscriber, so share a single destination. A command is intended for a single consumer (the target domain), so is given its own destination.</para>
/// <para>The destination name is created as follows:</para>
/// <list type="bullet">
/// <item><description><see cref="MessageType.Event"/>: the <see cref="Destination"/>; the <see cref="EventData.DomainName"/> is ignored.</description></item>
/// <item><description><see cref="MessageType.Command"/>: the <see cref="Destination"/> followed by the <see cref="AppendSeparatorCharacter"/> and the <see cref="EventData.DomainName"/> (the <i>target</i> domain). Where the domain name is <see langword="null"/> or empty the command is
/// <i>self-addressed</i>; that is, the <see cref="IHostSettings.DomainName"/> of the current host is used (matching the <see cref="EventFormatter"/> title defaulting). An <see cref="InvalidOperationException"/> is thrown where there is no <see cref="IHostSettings"/> available to resolve it.</description></item>
/// <item><description><see cref="MessageType.ReplyTo"/>: the <see cref="Destination"/> followed by the <see cref="AppendSeparatorCharacter"/> and the target requester domain in <see cref="EventData.DomainName"/>.</description></item>
/// </list>
/// <para>The command domain segment is normalized to invariant lowercase; the base destination and explicitly supplied destination names are unchanged.</para>
/// <para>Where a dead-letter destination is requested, the <see cref="AppendSeparatorCharacter"/> and '<c>dead-letter</c>' are appended to the resulting name.</para>
/// <para>Where not explicitly specified, the <see cref="Destination"/> will default to the value of the '<c>CoreEx:Events:Destination</c>' configuration setting, or '<c>default</c>' as a fallback.</para>
/// </remarks>
public class NamedDestinationProvider : IDestinationProvider
{
    private string? _destination = null;

    /// <summary>
    /// Gets the default <see cref="NamedDestinationProvider"/>.
    /// </summary>
    /// <remarks>The <see cref="Destination"/> is resolved from configuration (see class remarks) on first use and then retained for the lifetime of the process.</remarks>
    public static NamedDestinationProvider Default { get; } = new NamedDestinationProvider();

    /// <summary>
    /// Gets the character used to separate the <see cref="Destination"/> from the <see cref="EventData.DomainName"/> (<see cref="MessageType.Command"/> messages only) and from the '<c>dead-letter</c>' suffix. Defaults to '<c>-</c>'.
    /// </summary>
    public char AppendSeparatorCharacter { get; init; } = '-';

    /// <summary>
    /// Gets or sets the <see cref="Func{T, TResult}"/> used to format the <see cref="EventData.DomainName"/> for use in the destination name. Defaults to <see cref="string.ToLowerInvariant"/>.
    /// </summary>
    public Func<string, string> DomainNameFormatter { get; init => field = value.ThrowIfNull(); } = dn => dn.ToLowerInvariant();

    /// <summary>
    /// Gets or sets the optional requester domains that are allowed to receive replies.
    /// </summary>
    /// <remarks>Defaults to <see langword="null"/>, meaning any requester domain that passes the <see cref="ReplyToDomainValidator"/> is allowed. Broker send permissions remain the primary access control; this allowlist is optional defence in depth.</remarks>
    public ISet<string>? AllowedReplyToDomains { get; set; }

    /// <summary>
    /// Gets or sets the optional validator applied to the formatted requester domain of a <see cref="MessageType.ReplyTo"/> message.
    /// </summary>
    /// <remarks>The requester domain originates from an incoming message so is untrusted. Defaults to <see cref="IsSimpleDomainToken"/>, which suits most brokers (including Azure Service Bus) and prevents a reply targeting an arbitrary entity path.
    /// Replace where the messaging subsystem permits other valid names, or set to <see langword="null"/> to defer validation to the messaging subsystem.</remarks>
    public Func<string, bool>? ReplyToDomainValidator { get; set; } = IsSimpleDomainToken;

    /// <summary>
    /// Gets the base destination name (i.e. topic).
    /// </summary>
    /// <remarks>Where not explicitly set (initialized), the '<c>CoreEx:Events:Destination</c>' configuration setting is used (or '<c>default</c>' where not configured). The configured value is resolved on first access and then retained.
    /// <para>Setting a <see langword="null"/> or empty value will result in an <see cref="ArgumentException"/>.</para></remarks>
    public string Destination
    {
        get => _destination ??= Internal.GetConfigurationValue<string?>("CoreEx:Events:Destination", "default")!;
        init => _destination = value.ThrowIfNullOrEmpty();
    }

    /// <inheritdoc/>
    public string CreateFrom(EventData @event, bool isDeadLetter = false) => CreateNew(@event.ThrowIfNull().MessageType, @event.DomainName, isDeadLetter);

    /// <inheritdoc/>
    public string CreateFrom(string destination, bool isDeadLetter = false) => isDeadLetter ? $"{destination}{AppendSeparatorCharacter}dead-letter" : destination;

    /// <inheritdoc/>
    public string CreateNew(MessageType messageType = MessageType.Event, string? domainName = null, bool isDeadLetter = false)
    {
        return messageType switch
        {
            MessageType.Event => CreateFrom(Destination, isDeadLetter),
            MessageType.Command => CreateFrom($"{Destination}{AppendSeparatorCharacter}{GetCommandDomainName(domainName)}", isDeadLetter),
            MessageType.ReplyTo => CreateFrom($"{Destination}{AppendSeparatorCharacter}{GetReplyDomainName(domainName)}", isDeadLetter),
            _ => throw new NotSupportedException($"The message type '{messageType}' is not supported.")
        };
    }

    /// <summary>
    /// Gets the required target requester domain name for a reply.
    /// </summary>
    private string GetReplyDomainName(string? domainName)
    {
        if (string.IsNullOrWhiteSpace(domainName))
            throw new InvalidOperationException($"A domain name is required for '{nameof(MessageType.ReplyTo)}' messages.");

        var formatted = DomainNameFormatter(domainName);
        if (ReplyToDomainValidator is not null && !ReplyToDomainValidator(formatted))
            throw new InvalidOperationException($"The requester domain '{formatted}' is not a valid reply domain name.");

        if (AllowedReplyToDomains is not null && !AllowedReplyToDomains.Contains(formatted))
            throw new InvalidOperationException($"The requester domain '{formatted}' is not allowed to receive replies.");

        return formatted;
    }

    /// <summary>
    /// Determines whether the value is a simple domain token: starts with an ASCII letter or digit, followed by ASCII letters, digits, '<c>.</c>', '<c>_</c>' or '<c>-</c>'.
    /// </summary>
    /// <param name="value">The value to validate.</param>
    /// <returns><see langword="true"/> where a simple domain token; otherwise, <see langword="false"/>.</returns>
    public static bool IsSimpleDomainToken(string value)
    {
        if (string.IsNullOrEmpty(value) || !char.IsAsciiLetterOrDigit(value[0]))
            return false;

        foreach (var c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-'))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Gets the command target domain name; defaults to the <see cref="IHostSettings.DomainName"/> (i.e. self-addressed) where not specified.
    /// </summary>
    private string GetCommandDomainName(string? domainName)
    {
        if (!string.IsNullOrEmpty(domainName))
            return DomainNameFormatter(domainName);

        return DomainNameFormatter(ExecutionContext.GetService<IHostSettings>()?.DomainName
            ?? throw new InvalidOperationException($"A domain name is required for '{nameof(MessageType.Command)}' messages where the {nameof(IHostSettings)}.{nameof(IHostSettings.DomainName)} is not available to default the (self-addressed) target domain."));
    }
}
