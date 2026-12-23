using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace WpfStudio.Api.Import;

/// <summary>
/// Refuses YAML that is unsafe to load into a node tree:
/// <list type="bullet">
/// <item>Collections nested too deeply, also when only aliases nest them.</item>
/// <item>Aliases that do not name an earlier, complete value. The YAML specification forbids them, but the library accepts
/// them and builds a tree that contains itself. Hashing or printing such a tree, which a mapping key needs, ended the
/// process before YamlDotNet 18.1.2 (GHSA-r5w3-c3gf-w53h) and can still use up all memory after it.</item>
/// <item>Mapping keys that aliases make too large. A few hundred characters of nested aliases can stand for a key of many
/// gigabytes, and loading the tree already hashes every key.</item>
/// </list>
/// Only what aliases add to the keys is limited, so a document without aliases is never refused for its size here.
/// </summary>
internal sealed class GuardedYamlParser(IParser inner, int maxDepth, long maxKeyExpansion) : IParser
{
    private readonly Stack<OpenCollection> _open = new();
    private readonly Dictionary<AnchorName, Extent> _complete = [];
    // Counts through all documents of the stream, because all of them are loaded.
    private long _keyExpansion;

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
            case AnchorAlias alias:
                Expand(alias);
                break;
            case Scalar scalar:
                Complete(scalar.Anchor, Extent.Of(scalar));
                break;
            case SequenceStart or MappingStart:
                Open((NodeEvent)inner.Current);
                break;
            case SequenceEnd or MappingEnd:
                var closed = _open.Pop();
                Complete(closed.Anchor, closed.Extent);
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
        _open.Push(new OpenCollection(collection.Anchor, collection is MappingStart, NextKeyLevel, maxKeyExpansion));
        // From here on the name means this collection, even if an earlier value had it too.
        _complete.Remove(collection.Anchor);
    }

    private void Complete(AnchorName anchor, Extent extent)
    {
        if (!anchor.IsEmpty)
        {
            _complete[anchor] = extent;
        }
        if (_open.TryPeek(out var parent))
        {
            parent.Add(extent);
        }
    }

    private void Expand(AnchorAlias alias)
    {
        if (!_complete.TryGetValue(alias.Value, out var extent))
        {
            throw new YamlException(alias.Start, alias.End, $"The alias *{alias.Value} refers to the value it is part of, or to an anchor that no earlier value has.");
        }
        // The library compares equal keys without a depth limit of its own, so a long chain of aliases would end the process.
        if (_open.Count + extent.Height > maxDepth + 1)
        {
            throw new YamlException(alias.Start, alias.End, "The document nests too deeply.");
        }
        // Outside a key the value itself is shared, but the keys in it are printed again.
        var level = NextKeyLevel;
        _keyExpansion += level > 0 ? extent.KeyCost(level) : extent.Keys;
        if (_keyExpansion > maxKeyExpansion)
        {
            throw new YamlException(alias.Start, alias.End, "Its aliases make the mapping keys too large.");
        }
        Complete(AnchorName.Empty, extent);
    }

    private int NextKeyLevel => _open.TryPeek(out var parent) ? parent.NextKeyLevel : 0;

    /// <summary>What a value amounts to with its aliases written out.</summary>
    /// <param name="Height">How many collections nest in it, itself included; 0 for a scalar.</param>
    /// <param name="Text">About how many characters it prints to.</param>
    /// <param name="Keys">The cost of the mapping keys in it when it is not part of a key itself.</param>
    private readonly record struct Extent(int Height, long Text, long Keys)
    {
        /// <summary>The separators or brackets around a value.</summary>
        public const int Punctuation = 4;

        public static Extent Of(Scalar scalar) => new(0, scalar.Value.Length + Punctuation, 0);

        /// <summary>
        /// The characters handled when this value is a key (level 1) or sits deeper in one. The library builds a string for
        /// every collection in a key from the strings of its items, so each level copies all the text below it again.
        /// </summary>
        public long KeyCost(int level) => Text * (level + Height);
    }

    /// <summary>A collection whose end is still to come, and the sum of its items so far.</summary>
    /// <param name="anchor">Its name, or an empty one.</param>
    /// <param name="isMapping">Whether its items are keys and values in turn.</param>
    /// <param name="keyLevel">1 when it is a mapping key, more when it sits deeper in one, and 0 outside keys.</param>
    /// <param name="limit">Where to stop counting: nested aliases double the sums so often that they would overflow.</param>
    private sealed class OpenCollection(AnchorName anchor, bool isMapping, int keyLevel, long limit)
    {
        private bool _valueIsNext;
        private int _height;
        private long _text = Extent.Punctuation;
        private long _keys;

        public AnchorName Anchor => anchor;

        public Extent Extent => new(_height + 1, _text, _keys);

        private bool KeyIsNext => isMapping && !_valueIsNext;

        /// <summary>The key level of the next item.</summary>
        public int NextKeyLevel
        {
            get
            {
                if (keyLevel > 0)
                {
                    return keyLevel + 1;
                }
                return KeyIsNext ? 1 : 0;
            }
        }

        public void Add(Extent item)
        {
            var isKey = KeyIsNext;
            _height = Math.Max(_height, item.Height);
            _text = Math.Min(_text + item.Text, limit + 1);
            _keys = Math.Min(_keys + (isKey ? item.KeyCost(1) : item.Keys), limit + 1);
            _valueIsNext = isKey;
        }
    }
}
