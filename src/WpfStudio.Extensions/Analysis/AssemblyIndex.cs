using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// The types that one assembly offers, and the ones it only passes on to another.
/// </summary>
internal sealed class AssemblyIndex : IDisposable
{
    private readonly PEReader _file;
    private readonly MetadataReader _reader;
    private readonly Dictionary<string, TypeDefinitionHandle> _types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SupportAnswer> _marks;
    private readonly Dictionary<string, string> _forwards = new(StringComparer.Ordinal);

    private AssemblyIndex(PEReader file)
    {
        _file = file;
        _reader = file.GetMetadataReader();
        _marks = _reader.OuterMarks();
        foreach (var handle in _reader.TypeDefinitions)
        {
            _types.TryAdd(TypeNameProvider.NameOf(_reader, handle), handle);
        }

        foreach (var handle in _reader.ExportedTypes)
        {
            var type = _reader.GetExportedType(handle);
            if (type.Implementation.Kind == HandleKind.AssemblyReference)
            {
                var space = _reader.GetString(type.Namespace);
                var name = _reader.GetString(type.Name);
                var target = _reader.GetString(_reader.GetAssemblyReference((AssemblyReferenceHandle)type.Implementation).Name);
                _forwards.TryAdd(space.Length == 0 ? name : $"{space}.{name}", target);
            }
        }
    }

    /// <summary>
    /// Opens an assembly file. Returns null for one without managed code.
    /// </summary>
    public static AssemblyIndex? Open(string path)
    {
        var file = new PEReader(File.OpenRead(path));
        try
        {
            if (file.HasMetadata)
            {
                return new AssemblyIndex(file);
            }
        }
        catch (BadImageFormatException)
        {
            // Native code, which offers no types.
        }

        file.Dispose();

        return null;
    }

    /// <summary>
    /// The type with this name, or null.
    /// </summary>
    public IndexedType? Find(string type) => _types.TryGetValue(type, out var handle) ? new IndexedType(_reader, handle, _marks.GetValueOrDefault(type)) : null;

    /// <summary>
    /// The assembly that this one passes a type on to, or null.
    /// </summary>
    public string? ForwardOf(string type) => _forwards.GetValueOrDefault(type.Split('+').First());

    /// <inheritdoc/>
    public void Dispose() => _file.Dispose();
}
