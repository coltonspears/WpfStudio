using System.Globalization;

namespace Microsoft.ServiceHub.Framework;

/// <summary>
/// What someone who asks for a service tells it.
/// </summary>
public struct ServiceActivationOptions : IEquatable<ServiceActivationOptions>
{
    public IReadOnlyDictionary<string, string> ActivationArguments { get; set; }

    public IReadOnlyDictionary<string, string> ClientCredentials { get; set; }

    public CultureInfo ClientCulture { get; set; }

    public CultureInfo ClientUICulture { get; set; }

    public object ClientRpcTarget { get; set; }

    public void SetClientDefaults()
    {
        ClientCulture ??= CultureInfo.CurrentCulture;
        ClientUICulture ??= CultureInfo.CurrentUICulture;
    }

    public readonly bool Equals(ServiceActivationOptions other) =>
        Equals(ClientCulture, other.ClientCulture)
        && Equals(ClientUICulture, other.ClientUICulture)
        && HasSame(ActivationArguments, other.ActivationArguments)
        && HasSame(ClientCredentials, other.ClientCredentials);

    /// <inheritdoc/>
    public override readonly bool Equals(object obj) => obj is ServiceActivationOptions other && Equals(other);

    /// <inheritdoc/>
    public override readonly int GetHashCode() => HashCode.Combine(ClientCulture, ClientUICulture, ActivationArguments?.Count, ClientCredentials?.Count);

    private static bool HasSame(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right)
    {
        if (left is null || right is null)
        {
            return ReferenceEquals(left, right);
        }

        return left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && value == pair.Value);
    }
}
