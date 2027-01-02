namespace Microsoft.ServiceHub.Framework;

/// <summary>
/// Names a service that Visual Studio talks to in JSON.
/// </summary>
public class ServiceJsonRpcDescriptor : ServiceRpcDescriptor, IEquatable<ServiceJsonRpcDescriptor>
{
    public ServiceJsonRpcDescriptor(ServiceMoniker serviceMoniker, Formatters formatter, MessageDelimiters messageDelimiter)
        : this(serviceMoniker, clientInterface: null, formatter, messageDelimiter)
    {
    }

    public ServiceJsonRpcDescriptor(ServiceMoniker serviceMoniker, Type clientInterface, Formatters formatter, MessageDelimiters messageDelimiter)
        : base(serviceMoniker, clientInterface)
    {
        Formatter = formatter;
        MessageDelimiter = messageDelimiter;
    }

    protected ServiceJsonRpcDescriptor(ServiceJsonRpcDescriptor copyFrom)
        : base(copyFrom)
    {
        Formatter = copyFrom.Formatter;
        MessageDelimiter = copyFrom.MessageDelimiter;
    }

    /// <inheritdoc/>
    public override string Protocol => "json-rpc";

    public Formatters Formatter { get; }

    public MessageDelimiters MessageDelimiter { get; }

    public bool Equals(ServiceJsonRpcDescriptor other) =>
        other is not null
        && Moniker == other.Moniker
        && Formatter == other.Formatter
        && MessageDelimiter == other.MessageDelimiter;

    /// <inheritdoc/>
    public override bool Equals(object obj) => Equals(obj as ServiceJsonRpcDescriptor);

    /// <inheritdoc/>
    public override int GetHashCode() => Moniker.GetHashCode();

    /// <inheritdoc/>
    protected override ServiceRpcDescriptor Clone() => new ServiceJsonRpcDescriptor(this);

    /// <summary>
    /// How messages are written.
    /// </summary>
    public enum Formatters
    {
        UTF8 = 0,
        MessagePack = 1,
        UTF8SystemTextJson = 2
    }

    /// <summary>
    /// What tells one message from the next.
    /// </summary>
    public enum MessageDelimiters
    {
        HttpLikeHeaders = 0,
        BigEndianInt32LengthHeader = 1
    }
}
