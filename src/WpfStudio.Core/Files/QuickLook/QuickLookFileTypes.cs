using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace WpfStudio.Core.Files.QuickLook;

/// <summary>What kind of file quick look is showing, as far as its first bytes tell.</summary>
public enum QuickLookFamily { Unknown, Image, Program, Archive, Document, Font, Media, Data }

/// <summary>A recognised file type: a short description for the info line and the family it belongs to.</summary>
public sealed record QuickLookFileType(string Description, QuickLookFamily Family)
{
    public static QuickLookFileType Unknown { get; } = new("Binary file of an unrecognised type", QuickLookFamily.Unknown);
}

/// <summary>Facts read from a .NET assembly's metadata, without loading it.</summary>
public sealed record QuickLookAssemblyInfo(string Name, string Version, string TargetFramework, string Architecture);

/// <summary>
/// Recognises files by their magic number, not their extension, and says which ones quick look shows as pictures.
/// </summary>
public static class QuickLookFileTypes
{
    /// <summary>How many bytes <see cref="Detect"/> looks at.</summary>
    public const int HeaderLength = 64;

    /// <summary>The picture formats Windows decodes on every machine; quick look shows these as images.</summary>
    public static IReadOnlyList<string> ImageExtensions { get; } = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".tif", ".tiff"];

    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>Programs and scripts: opening one "in the default app" would run it, so quick look never offers that.</summary>
    public static bool IsRunnable(string path) => Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".dll" or ".com" or ".bat" or ".cmd" or ".ps1" or ".psm1"
        or ".vbs" or ".vbe" or ".js" or ".jse" or ".wsf" or ".wsh" or ".msi" or ".msp" or ".msix" or ".appx" or ".scr" or ".pif" or ".lnk" or ".hta" or ".cpl"
        or ".reg" or ".jar" or ".sys" or ".application" or ".appref-ms" or ".url" or ".vsix" or ".msc" or ".inf";

    public static QuickLookFileType Detect(ReadOnlySpan<byte> header, string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (Starts(header, [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A])) return new("PNG image", QuickLookFamily.Image);
        if (Starts(header, [0xFF, 0xD8, 0xFF])) return new("JPEG image", QuickLookFamily.Image);
        if (Starts(header, "GIF87a"u8) || Starts(header, "GIF89a"u8)) return new("GIF image", QuickLookFamily.Image);
        if (Starts(header, "BM"u8) && extension is ".bmp" or ".dib") return new("Bitmap image", QuickLookFamily.Image);
        if (Starts(header, [0x00, 0x00, 0x01, 0x00]) && extension == ".ico") return new("Icon", QuickLookFamily.Image);
        if (Starts(header, [0x00, 0x00, 0x02, 0x00]) && extension == ".cur") return new("Cursor", QuickLookFamily.Image);
        if (Starts(header, "II*\0"u8) || Starts(header, "MM\0*"u8)) return new("TIFF image", QuickLookFamily.Image);
        if (Starts(header, "RIFF"u8) && header.Length >= 12)
        {
            var kind = header.Slice(8, 4);
            if (kind.SequenceEqual("WEBP"u8)) return new("WebP image", QuickLookFamily.Image);
            if (kind.SequenceEqual("WAVE"u8)) return new("WAVE audio", QuickLookFamily.Media);
            if (kind.SequenceEqual("AVI "u8)) return new("AVI video", QuickLookFamily.Media);
        }
        if (Starts(header, "MZ"u8)) return new(extension == ".dll" ? "Windows library (PE)" : "Windows program or library (PE)", QuickLookFamily.Program);
        if (Starts(header, "BSJB"u8)) return new("Portable PDB debugging symbols", QuickLookFamily.Data);
        if (Starts(header, "Microsoft C/C++ MSF 7.00"u8)) return new("Windows PDB debugging symbols", QuickLookFamily.Data);
        if (Starts(header, [0xCE, 0xCA, 0xEF, 0xBE])) return new(".NET resources file", QuickLookFamily.Data);
        if (Starts(header, "PK\x03\x04"u8) || Starts(header, "PK\x05\x06"u8))
            return new(extension switch
            {
                ".nupkg" => "NuGet package (zip)",
                ".snupkg" => "NuGet symbol package (zip)",
                ".vsix" => "Visual Studio extension (zip)",
                ".docx" => "Word document (zip)",
                ".xlsx" => "Excel workbook (zip)",
                ".pptx" => "PowerPoint presentation (zip)",
                ".jar" => "Java archive (zip)",
                ".msix" or ".appx" => "Windows app package (zip)",
                _ => "Zip archive",
            }, QuickLookFamily.Archive);
        if (Starts(header, [0x1F, 0x8B])) return new("Gzip archive", QuickLookFamily.Archive);
        if (Starts(header, [(byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C])) return new("7-Zip archive", QuickLookFamily.Archive);
        if (Starts(header, "Rar!"u8)) return new("RAR archive", QuickLookFamily.Archive);
        if (Starts(header, "%PDF-"u8)) return new("PDF document", QuickLookFamily.Document);
        if (Starts(header, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1])) return new(extension == ".msi" ? "Windows Installer package" : "Compound document (OLE)", QuickLookFamily.Document);
        if (Starts(header, [0x00, 0x01, 0x00, 0x00]) && extension is ".ttf" or ".otf" or ".ttc" || Starts(header, "true"u8)) return new("TrueType font", QuickLookFamily.Font);
        if (Starts(header, "OTTO"u8)) return new("OpenType font (CFF)", QuickLookFamily.Font);
        if (Starts(header, "ttcf"u8)) return new("TrueType font collection", QuickLookFamily.Font);
        if (Starts(header, "wOFF"u8)) return new("WOFF web font", QuickLookFamily.Font);
        if (Starts(header, "wOF2"u8)) return new("WOFF2 web font", QuickLookFamily.Font);
        if (Starts(header, "SQLite format 3\0"u8)) return new("SQLite database", QuickLookFamily.Data);
        if (Starts(header, "ID3"u8) || Starts(header, [0xFF, 0xFB])) return new("MP3 audio", QuickLookFamily.Media);
        if (header.Length >= 12 && header.Slice(4, 4).SequenceEqual("ftyp"u8)) return new("MP4 or QuickTime media", QuickLookFamily.Media);
        if (Starts(header, [0xCA, 0xFE, 0xBA, 0xBE])) return new("Java class file", QuickLookFamily.Program);
        if (Starts(header, [0x7F, (byte)'E', (byte)'L', (byte)'F'])) return new("Linux or Unix program (ELF)", QuickLookFamily.Program);
        if (Starts(header, "<?xml"u8) || Starts(header, [0xEF, 0xBB, 0xBF, (byte)'<'])) return new("XML text", QuickLookFamily.Data);
        if (header.Length >= 4 && header[..4].SequenceEqual("<svg"u8)) return new("SVG drawing (text)", QuickLookFamily.Image);
        return QuickLookFileType.Unknown;
    }

    /// <summary>
    /// The assembly name, version, target framework and processor of a .NET assembly, read from its metadata; null for a
    /// native program, a damaged file or one that is not a PE file. Nothing is loaded or run.
    /// </summary>
    public static QuickLookAssemblyInfo? ReadAssembly(Stream stream)
    {
        try
        {
            using var reader = new PEReader(stream, PEStreamOptions.LeaveOpen);
            if (!reader.HasMetadata) return null;
            var metadata = reader.GetMetadataReader();
            if (!metadata.IsAssembly) return null;
            var assembly = metadata.GetAssemblyDefinition();
            var name = metadata.GetString(assembly.Name);
            var framework = "";
            foreach (var handle in assembly.GetCustomAttributes())
            {
                var attribute = metadata.GetCustomAttribute(handle);
                if (AttributeTypeName(metadata, attribute) != "System.Runtime.Versioning.TargetFrameworkAttribute") continue;
                var blob = metadata.GetBlobReader(attribute.Value);
                if (blob.Length >= 2 && blob.ReadUInt16() == 1) framework = FrameworkName(blob.ReadSerializedString() ?? "");
                break;
            }
            var headers = reader.PEHeaders;
            var architecture = headers.CoffHeader.Machine switch
            {
                Machine.Amd64 => "x64",
                Machine.Arm64 => "ARM64",
                Machine.I386 when headers.CorHeader is { } cor && (cor.Flags & CorFlags.ILOnly) != 0 && (cor.Flags & CorFlags.Requires32Bit) == 0 => "Any CPU",
                Machine.I386 => "x86",
                Machine.Arm or Machine.ArmThumb2 => "ARM",
                var other => other.ToString(),
            };
            return new(name, assembly.Version.ToString(), framework, architecture);
        }
        catch (Exception exception) when (exception is BadImageFormatException or InvalidOperationException or ArgumentException or IOException) { return null; }
    }

    /// <summary>".NETCoreApp,Version=v8.0" → "net8.0", ".NETFramework,Version=v4.8" → "net48"; anything else as it is.</summary>
    public static string FrameworkName(string attribute)
    {
        var parts = attribute.Split(",Version=v", 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2) return attribute;
        return parts[0] switch
        {
            ".NETCoreApp" => "net" + parts[1],
            ".NETFramework" => "net" + parts[1].Replace(".", "", StringComparison.Ordinal),
            ".NETStandard" => "netstandard" + parts[1],
            _ => attribute,
        };
    }

    private static string AttributeTypeName(MetadataReader metadata, CustomAttribute attribute)
    {
        EntityHandle type;
        if (attribute.Constructor.Kind == HandleKind.MemberReference) type = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
        else if (attribute.Constructor.Kind == HandleKind.MethodDefinition) type = metadata.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType();
        else return "";
        return type.Kind switch
        {
            HandleKind.TypeReference => metadata.GetTypeReference((TypeReferenceHandle)type) is var reference ? metadata.GetString(reference.Namespace) + "." + metadata.GetString(reference.Name) : "",
            HandleKind.TypeDefinition => metadata.GetTypeDefinition((TypeDefinitionHandle)type) is var definition ? metadata.GetString(definition.Namespace) + "." + metadata.GetString(definition.Name) : "",
            _ => "",
        };
    }

    private static bool Starts(ReadOnlySpan<byte> header, ReadOnlySpan<byte> magic) => header.StartsWith(magic);
}
