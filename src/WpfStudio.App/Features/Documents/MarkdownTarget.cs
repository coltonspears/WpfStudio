using System.IO;

namespace WpfStudio.App.Features.Documents;

public enum MarkdownTargetKind { None, Anchor, Web, File }

/// <summary>
/// Where a link or image in a Markdown file leads. A document can come from anywhere, so only web addresses and files on
/// this computer count: merely looking at a file on another computer would send it the user's Windows sign-in.
/// </summary>
/// <param name="Value">The heading's anchor, the web address, or the file's full path.</param>
public readonly record struct MarkdownTarget(MarkdownTargetKind Kind, string Value)
{
    private static readonly MarkdownTarget Nowhere = new(MarkdownTargetKind.None, "");

    public static MarkdownTarget Resolve(string documentPath, string target)
    {
        target = target.Trim();
        if (target.Length == 0) return Nowhere;
        if (target[0] == '#') return new(MarkdownTargetKind.Anchor, Decode(target[1..]).ToLowerInvariant());
        if (target.StartsWith("//", StringComparison.Ordinal)) target = "https:" + target;
        if (Uri.TryCreate(target, UriKind.Absolute, out var address) && (address.Scheme != Uri.UriSchemeFile || target.StartsWith("file:", StringComparison.OrdinalIgnoreCase)))
        {
            if (address.Scheme is "http" or "https") return new(MarkdownTargetKind.Web, address.AbsoluteUri);
            return address.IsFile && !address.IsUnc ? File(documentPath, address.LocalPath) : Nowhere;
        }
        var end = target.IndexOfAny(['?', '#']);
        var path = Decode(end < 0 ? target : target[..end]);
        return path.Length == 0 ? Nowhere : File(documentPath, path);
    }

    private static MarkdownTarget File(string documentPath, string path)
    {
        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(documentPath)) ?? "";
            // "/docs/a.md" is written from the top of a repository, which is one of the folders above the document.
            var isRooted = path[0] is '/' or '\\' && !path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith("//", StringComparison.Ordinal);
            var full = isRooted ? FromTop(folder, path.TrimStart('/', '\\')) : Path.GetFullPath(Path.Combine(folder, path));
            // Another computer, or a device. A document that is on a share itself may name its neighbours.
            if (full.StartsWith(@"\\", StringComparison.Ordinal) && !string.Equals(Path.GetPathRoot(full), Path.GetPathRoot(folder), StringComparison.OrdinalIgnoreCase)) return Nowhere;
            return new(MarkdownTargetKind.File, full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Nowhere;
        }
    }

    private static string FromTop(string folder, string path)
    {
        for (var above = folder; above is { Length: > 0 }; above = Path.GetDirectoryName(above))
            if (Path.Combine(above, path) is var candidate && (System.IO.File.Exists(candidate) || Directory.Exists(candidate))) return Path.GetFullPath(candidate);
        return Path.GetFullPath(Path.Combine(folder, path));
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text);
}
