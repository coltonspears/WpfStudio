using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WpfStudio.Core.IO;
using WpfStudio.Mcp;

namespace WpfStudio.App.Features.Agents;

/// <summary>What Settings › Agents keeps between runs. The token is stored protected for the Windows account, never in the clear.</summary>
public sealed record McpConfiguration
{
    /// <summary>Off until the user turns it on: nothing listens before that.</summary>
    public bool Enabled { get; init; }
    public int Port { get; init; } = StudioMcpOptions.DefaultPort;
    public bool AllowControl { get; init; } = true;
    /// <summary>Off until the user turns it on. A file saved before this setting existed has no such field and loads with it off.</summary>
    public bool AllowBuild { get; init; }
    public bool AllowLaunch { get; init; }
    /// <summary>Whether tools may write the editor's unsaved text to disk. Off until the user turns it on; older files load with it off.</summary>
    public bool AllowSaveDocuments { get; init; }
    public string? ProtectedToken { get; init; }
}

public sealed class McpSettingsStore(string directory)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("WpfStudio.Mcp.Token.v1");
    private readonly string _path = Path.Combine(directory, "mcp.json");

    /// <summary>A file that cannot be read gives the defaults: the server stays off, which is the safe state.</summary>
    public async Task<McpConfiguration> LoadAsync(CancellationToken token = default)
    {
        if (!File.Exists(_path)) return new();
        try
        {
            return JsonSerializer.Deserialize<McpConfiguration>(await File.ReadAllTextAsync(_path, token)) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public Task SaveAsync(McpConfiguration settings, CancellationToken token = default) =>
        AtomicFile.WriteAsync(_path, JsonSerializer.SerializeToUtf8Bytes(settings, Indented), token);

    public static string Protect(string token)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(token);
        try
        {
            return Convert.ToBase64String(ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>Null when there is no token, or when this Windows account cannot unlock the saved one (a copied profile, another machine).</summary>
    public static string? ReadToken(McpConfiguration settings)
    {
        if (string.IsNullOrEmpty(settings.ProtectedToken)) return null;
        byte[]? bytes = null;
        try
        {
            bytes = ProtectedData.Unprotect(Convert.FromBase64String(settings.ProtectedToken), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
        finally
        {
            if (bytes is not null) CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
