using System.Collections.Concurrent;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace WpfStudio.Workspace.Decompilation;

/// <summary>
/// A project compiles against reference assemblies, which declare types and members but have no method bodies. To show
/// code, the implementation of the same assembly is found where the runtime or the package keeps it: a targeting pack's
/// <c>packs/X.Ref/1.2.3/ref/tfm/A.dll</c> has its implementation in <c>shared/X/1.2.3/A.dll</c>, a package's <c>ref/tfm/A.dll</c>
/// in its <c>lib/</c> or <c>runtimes/*/lib/</c> folders, and a project's <c>obj/…/ref/A.dll</c> beside that folder.
/// </summary>
internal static class ImplementationAssemblies
{
    private static readonly ConcurrentDictionary<string, string?> Found = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The assembly the application runs for a compile-time reference: the implementation of a reference assembly, a package's Windows
    /// runtime asset in place of its generic library, or else the assembly itself. Null for a reference assembly with no implementation found.
    /// </summary>
    public static string? Resolve(string path)
    {
        path = Path.GetFullPath(path);
        return Found.GetOrAdd(path, static compiled =>
        {
            bool reference = IsReferenceAssembly(compiled);
            return Candidates(compiled).FirstOrDefault(candidate => File.Exists(candidate) && SameName(compiled, candidate) && !IsReferenceAssembly(candidate))
                ?? (reference ? null : compiled);
        });
    }

    /// <summary>Whether the assembly carries <c>ReferenceAssemblyAttribute</c>, which compilers put on assemblies built without bodies.</summary>
    public static bool IsReferenceAssembly(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) return false;
            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly) return false;
            foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attribute = reader.GetCustomAttribute(handle);
                var (ns, name) = attribute.Constructor.Kind switch
                {
                    HandleKind.MemberReference when reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } parent
                        => (reader.GetTypeReference((TypeReferenceHandle)parent).Namespace, reader.GetTypeReference((TypeReferenceHandle)parent).Name),
                    HandleKind.MethodDefinition => (reader.GetTypeDefinition(reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType()).Namespace,
                        reader.GetTypeDefinition(reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType()).Name),
                    _ => (default(StringHandle), default(StringHandle))
                };
                if (!ns.IsNil && !name.IsNil && reader.StringComparer.Equals(name, "ReferenceAssemblyAttribute") && reader.StringComparer.Equals(ns, "System.Runtime.CompilerServices")) return true;
            }
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Where the implementation may be, most likely first.</summary>
    internal static IEnumerable<string> Candidates(string reference)
    {
        var file = Path.GetFileName(reference);
        var folder = Path.GetDirectoryName(reference);
        if (folder is null) yield break;
        // A project's reference assembly: obj/Debug/net10.0/ref/A.dll beside obj/Debug/net10.0/A.dll.
        if (Path.GetFileName(folder) is var leaf && (leaf.Equals("ref", StringComparison.OrdinalIgnoreCase) || leaf.Equals("refint", StringComparison.OrdinalIgnoreCase)))
        {
            if (Path.GetDirectoryName(folder) is { } beside) yield return Path.Combine(beside, file);
            yield break;
        }
        // packs/Name.Ref/1.2.3/ref/tfm/A.dll, or the same pack restored as a package: name.ref/1.2.3/ref/tfm/A.dll. A package's
        // compile asset can also be its lib/tfm/A.dll, which a runtimes/<rid>/lib asset replaces when the application runs.
        var tfm = Path.GetFileName(folder);
        var assetFolder = Path.GetDirectoryName(folder);
        if (assetFolder is null) yield break;
        var kind = Path.GetFileName(assetFolder);
        bool isReference = kind.Equals("ref", StringComparison.OrdinalIgnoreCase);
        if (!isReference && !kind.Equals("lib", StringComparison.OrdinalIgnoreCase)) yield break;
        var versionFolder = Path.GetDirectoryName(assetFolder);
        var idFolder = versionFolder is null ? null : Path.GetDirectoryName(versionFolder);
        if (versionFolder is null || idFolder is null) yield break;
        var id = Path.GetFileName(idFolder);
        var version = Path.GetFileName(versionFolder);
        if (isReference && id.EndsWith(".Ref", StringComparison.OrdinalIgnoreCase))
        {
            var runtime = id[..^4];
            var roots = new List<string>();
            if (Path.GetDirectoryName(idFolder) is { } packs && Path.GetFileName(packs).Equals("packs", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(packs) is { } installation) roots.Add(installation);
            if (RunningDotnetRoot() is { } running && !roots.Contains(running, StringComparer.OrdinalIgnoreCase)) roots.Add(running);
            foreach (var root in roots)
            foreach (var candidate in SharedRuntimeCandidates(root, runtime, version, file)) yield return candidate;
            yield break;
        }
        // A package: its Windows runtime asset first, because a WPF application runs on Windows and NuGet copies that asset over the
        // generic one; then, for a reference assembly, lib/tfm and any other framework's lib folder, newest first. The project's own
        // RuntimeIdentifier is not consulted: any win RID's asset is preferred, "win" itself, then win-x64, then the others by name.
        foreach (var candidate in WindowsRuntimeAssets(versionFolder, tfm, file)) yield return candidate;
        if (!isReference) yield break;
        yield return Path.Combine(versionFolder, "lib", tfm, file);
        var lib = Path.Combine(versionFolder, "lib");
        if (Directory.Exists(lib))
            foreach (var other in Directory.EnumerateDirectories(lib).OrderByDescending(FrameworkRank))
                yield return Path.Combine(other, file);
    }

    /// <summary>
    /// <c>runtimes/win*/lib/&lt;tfm&gt;/A.dll</c> of a package, for the compile asset's framework first and then the others, newest first
    /// (.NET before .NET Standard). Assets of other operating systems are never chosen.
    /// </summary>
    private static IEnumerable<string> WindowsRuntimeAssets(string versionFolder, string tfm, string file)
    {
        var runtimes = Path.Combine(versionFolder, "runtimes");
        if (!Directory.Exists(runtimes)) yield break;
        var windows = Directory.EnumerateDirectories(runtimes)
            .Where(rid => Path.GetFileName(rid) is var name && (name.Equals("win", StringComparison.OrdinalIgnoreCase) || name.StartsWith("win-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("win7", StringComparison.OrdinalIgnoreCase) || name.StartsWith("win8", StringComparison.OrdinalIgnoreCase) || name.StartsWith("win10", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(rid => Path.GetFileName(rid) switch
            {
                var name when name.Equals("win", StringComparison.OrdinalIgnoreCase) => 0,
                var name when name.Equals("win-x64", StringComparison.OrdinalIgnoreCase) => 1,
                _ => 2
            }).ThenBy(rid => Path.GetFileName(rid), StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var rid in windows) yield return Path.Combine(rid, "lib", tfm, file);
        foreach (var rid in windows)
        {
            var lib = Path.Combine(rid, "lib");
            if (!Directory.Exists(lib)) continue;
            foreach (var other in Directory.EnumerateDirectories(lib).Where(other => !Path.GetFileName(other).Equals(tfm, StringComparison.OrdinalIgnoreCase)).OrderByDescending(FrameworkRank))
                yield return Path.Combine(other, file);
        }
    }

    /// <summary>Orders framework folders newest first: net5.0 and later and netcoreapp above netstandard, above anything else.</summary>
    private static (int Family, System.Version Version) FrameworkRank(string folder)
    {
        var name = Path.GetFileName(folder).ToLowerInvariant();
        static System.Version Parse(string text) => System.Version.TryParse(text.Contains('.') ? text : text + ".0", out var parsed) ? parsed : new System.Version();
        if (name.StartsWith("netstandard", StringComparison.Ordinal)) return (1, Parse(name["netstandard".Length..]));
        if (name.StartsWith("netcoreapp", StringComparison.Ordinal)) return (2, Parse(name["netcoreapp".Length..]));
        if (name.StartsWith("net", StringComparison.Ordinal) && name.Length > 3 && char.IsDigit(name[3]) && name.Contains('.')) return (2, Parse(name[3..].Split('-')[0]));
        return (0, new System.Version());
    }

    private static IEnumerable<string> SharedRuntimeCandidates(string root, string runtime, string version, string file)
    {
        var shared = Path.Combine(root, "shared");
        if (!Directory.Exists(shared)) yield break;
        var runtimeFolder = Directory.EnumerateDirectories(shared).FirstOrDefault(folder => Path.GetFileName(folder).Equals(runtime, StringComparison.OrdinalIgnoreCase));
        if (runtimeFolder is null) yield break;
        yield return Path.Combine(runtimeFolder, version, file);
        // The pack's own version may not be installed as a runtime: prefer the same major and minor, then the newest.
        var majorMinor = string.Join('.', version.Split('.').Take(2)) + ".";
        foreach (var installed in Directory.EnumerateDirectories(runtimeFolder)
            .Select(folder => (Folder: folder, Version: System.Version.TryParse(Path.GetFileName(folder).Split('-')[0], out var parsed) ? parsed : new System.Version()))
            .OrderBy(item => Path.GetFileName(item.Folder).StartsWith(majorMinor, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenByDescending(item => item.Version))
            yield return Path.Combine(installed.Folder, file);
    }

    /// <summary>The installation this worker runs on: its core library is in <c>root/shared/Microsoft.NETCore.App/version/</c>.</summary>
    private static string? RunningDotnetRoot()
    {
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var shared = runtime is null ? null : Path.GetDirectoryName(Path.GetDirectoryName(runtime));
        return shared is not null && Path.GetFileName(shared).Equals("shared", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(shared) : null;
    }

    private static bool SameName(string reference, string candidate) =>
        string.Equals(AssemblyNameOf(reference), AssemblyNameOf(candidate), StringComparison.OrdinalIgnoreCase);

    private static string? AssemblyNameOf(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) return null;
            var reader = pe.GetMetadataReader();
            return reader.IsAssembly ? reader.GetString(reader.GetAssemblyDefinition().Name) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException)
        {
            return null;
        }
    }
}
