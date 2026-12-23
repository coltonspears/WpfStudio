using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace WpfStudio.Api.Import;

/// <summary>
/// Refuses YAML that is unsafe to load into a node tree: collections nested too deeply, and aliases that do not name an
/// earlier, complete value. The YAML specification forbids the second kind, but the library accepts them and builds a
/// tree that contains itself. Hashing or printing such a tree, which a mapping key needs, ended the process before
/// YamlDotNet 18.1.2 (GHSA-r5w3-c3gf-w53h) and can still use up all memory after it.
/// </summary>
internal sealed class GuardedYamlParser(IParser inner, int maxDepth) : IParser
{
    private readonly Stack<AnchorName> _open = new();
    private readonly HashSet<AnchorName> _complete = [];

    public ParsingEvent? Current => inner.Current;

    public bool MoveNext()
    {
        if (!inner.MoveNext())
        {
            return false;
        }
        switch (inner.Current)
        {
            case DocumentStart:
                _complete.Clear();
                break;
            case AnchorAlias alias when !_complete.Contains(alias.Value):
                throw new YamlException(alias.Start, alias.End, $"The alias *{alias.Value} refers to the value it is part of, or to an anchor that no earlier value has.");
            case Scalar { Anchor.IsEmpty: false } scalar:
                _complete.Add(scalar.Anchor);
                break;
            case SequenceStart or MappingStart:
                Open((NodeEvent)inner.Current);
                break;
            case SequenceEnd or MappingEnd:
                Close();
                break;
        }
        return true;
    }

    private void Open(NodeEvent collection)
    {
        // The collection itself may sit at the deepest level allowed, so one more than that can be open.
        if (_open.Count > maxDepth)
        {
            throw new YamlException(collection.Start, collection.End, "The document nests too deeply.");
        }
        _open.Push(collection.Anchor);
        // From here on the name means this collection, even if an earlier value had it too.
        _complete.Remove(collection.Anchor);
    }

    private void Close()
    {
        var anchor = _open.Pop();
        if (!anchor.IsEmpty)
        {
            _complete.Add(anchor);
        }
    }
}
