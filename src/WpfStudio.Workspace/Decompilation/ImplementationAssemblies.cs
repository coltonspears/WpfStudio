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

    /// <summary>The implementation of a reference assembly, or the assembly itself when it is not one; null when none was found.</summary>
    public static string? Resolve(string path)
    {
        path = Path.GetFullPath(path);
        if (!IsReferenceAssembly(path)) return path;
        return Found.GetOrAdd(path, static reference => Candidates(reference).FirstOrDefault(candidate => File.Exists(candidate)
            && SameName(reference, candidate) && !IsReferenceAssembly(candidate)));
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
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException) { return false; }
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
        // packs/Name.Ref/1.2.3/ref/tfm/A.dll, or the same pack restored as a package: name.ref/1.2.3/ref/tfm/A.dll.
        var tfm = Path.GetFileName(folder);
        var refFolder = Path.GetDirectoryName(folder);
        if (refFolder is null || !Path.GetFileName(refFolder).Equals("ref", StringComparison.OrdinalIgnoreCase)) yield break;
        var versionFolder = Path.GetDirectoryName(refFolder);
        var idFolder = versionFolder is null ? null : Path.GetDirectoryName(versionFolder);
        if (versionFolder is null || idFolder is null) yield break;
        var id = Path.GetFileName(idFolder);
        var version = Path.GetFileName(versionFolder);
        if (id.EndsWith(".Ref", StringComparison.OrdinalIgnoreCase))
        {
            var runtime = id[..^4];
            var roots = new List<string>();
            if (Path.GetDirectoryName(idFolder) is { } packs && Path.GetFileName(packs).Equals("packs", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(packs) is { } installation) roots.Add(installation);
            if (RunningDotnetRoot() is { } running && !roots.Contains(running, StringComparer.OrdinalIgnoreCase)) roots.Add(running);
            foreach (var root in roots)
            foreach (var candidate in SharedRuntimeCandidates(root, runtime, version, file)) yield return candidate;
            yield break;
        }
        // A package: lib/tfm, then the runtime-specific assets, then any other framework's lib folder, newest first.
        yield return Path.Combine(versionFolder, "lib", tfm, file);
        var runtimes = Path.Combine(versionFolder, "runtimes");
        if (Directory.Exists(runtimes))
        {
            var preferred = OperatingSystem.IsWindows() ? "win" : "unix";
            foreach (var rid in Directory.EnumerateDirectories(runtimes).OrderBy(rid => Path.GetFileName(rid).StartsWith(preferred, StringComparison.OrdinalIgnoreCase) ? 0 : 1))
                yield return Path.Combine(rid, "lib", tfm, file);
        }
        var lib = Path.Combine(versionFolder, "lib");
        if (Directory.Exists(lib))
            foreach (var other in Directory.EnumerateDirectories(lib).OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                yield return Path.Combine(other, file);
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
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException) { return null; }
    }
}
