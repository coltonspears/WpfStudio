using System.Text.Json;

namespace WpfStudio.Extensions.Packages;

/// <summary>
/// Reads the file in which a pack names the extensions it brings together.
/// </summary>
internal static class PackReader
{
    /// <summary>
    /// The file's name ending.
    /// </summary>
    public const string FileEnding = ".vsext";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>
    /// The extensions that a pack names.
    /// </summary>
    /// <param name="content">The file's content.</param>
    /// <exception cref="JsonException">The file can't be read.</exception>
    public static IReadOnlyList<Companion> Read(byte[] content)
    {
        using var stream = new MemoryStream(content);
        var pack = JsonSerializer.Deserialize<Pack>(stream, Options);

        return
        [
            .. (pack?.Extensions ?? [])
                .Where(member => !string.IsNullOrWhiteSpace(member.VsixId))
                .Select(member => new Companion(member.VsixId ?? "", string.IsNullOrWhiteSpace(member.Name) ? member.VsixId ?? "" : member.Name))
        ];
    }

    private sealed record Pack(IReadOnlyList<Member>? Extensions);

    private sealed record Member(string? VsixId, string? Name);
}
