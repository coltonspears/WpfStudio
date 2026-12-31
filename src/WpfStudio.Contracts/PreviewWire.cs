#if !NETFRAMEWORK
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfStudio.Contracts;

/// <summary>How the editor and the .NET preview host write their messages. Both ends take it from here, because they must agree.</summary>
public static class PreviewWire
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        // Layout has sizes that are not numbers: Auto is NaN, and no maximum is infinity.
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
}
#endif
