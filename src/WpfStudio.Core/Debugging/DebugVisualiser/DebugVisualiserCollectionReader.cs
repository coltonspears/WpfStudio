using System.Globalization;

namespace WpfStudio.Core.Debugging.DebugVisualiser;

/// <summary>
/// One item of a collection: its position, the value itself and, in a dictionary, its key. <paramref name="Members"/>
/// are the members of an item that is an object, as the debugger lists them; empty for a string, a number or null.
/// </summary>
public sealed record DebugVisualiserItem(int Index, DebugVisualiserValue Value, DebugVisualiserValue? Key, IReadOnlyList<DebugVisualiserValue> Members);

/// <summary>
/// Reads a collection's items a page at a time from the members the debugger lists, without running any of the
/// program's code: no enumerator, no indexer, no <c>ToString</c>. netcoredbg lists an array's items as <c>[0]</c>,
/// <c>[1]</c>…, and any other object as its fields and properties, so a collection is read through the array it keeps
/// its items in:
/// <list type="bullet">
/// <item>an array, or a collection the debugger already lists by index: those items;</item>
/// <item><c>List&lt;T&gt;</c>, <c>Stack&lt;T&gt;</c>, <c>ImmutableArray&lt;T&gt;</c>: the first <c>_size</c> items of
/// <c>_items</c>, <c>_array</c> or <c>array</c>; <c>Queue&lt;T&gt;</c> from <c>_head</c>, wrapping round;</item>
/// <item><c>Dictionary&lt;K,V&gt;</c> and <c>HashSet&lt;T&gt;</c>: the used slots of <c>_entries</c>;</item>
/// <item><c>Collection&lt;T&gt;</c> and so <c>ObservableCollection&lt;T&gt;</c>, <c>ReadOnlyCollection&lt;T&gt;</c>,
/// <c>ReadOnlyDictionary&lt;K,V&gt;</c>, <c>BindingList&lt;T&gt;</c>: the list or dictionary they wrap.</item>
/// </list>
/// Anything else (a sequence computed as it is enumerated, a linked or tree-shaped collection) is <see cref="Unsupported"/>.
/// </summary>
public sealed class DebugVisualiserCollectionReader(IDebugVisualiserSource source, DebugVisualiserValue collection)
{
    /// <summary>Items read per page: the table never asks for the whole of a large collection.</summary>
    public const int PageSize = 100;
    /// <summary>Members read from each object item; more than a table can show as columns.</summary>
    public const int MemberLimit = 60;
    private const int MaxDepth = 4;
    private static readonly string[] EntryStores = ["_entries", "entries"];
    private static readonly string[] ArrayStores = ["_items", "_array", "array", "_elements", "items", "_list"];
    private static readonly string[] Wrapped = ["items", "_items", "list", "_list", "m_list", "_dictionary", "m_dictionary", "dictionary", "_collection", "collection", "_set", "m_set"];
    private static readonly string[] Sizes = ["_size", "_count", "size", "count", "_length"];

    private enum Layout { Direct, Array, Entries }
    private Layout layout;
    private int store;
    private int limit = -1;
    private int head;
    private int capacity = -1;
    private int position;
    private bool finished;
    private bool opened;

    /// <summary>Set by <see cref="OpenAsync"/> when the items cannot be read: why, in words for the user.</summary>
    public string? Unsupported { get; private set; }
    /// <summary>Keys and values, rather than items.</summary>
    public bool IsDictionary { get; private set; }
    /// <summary>How many items the collection holds, when the debugger shows it; null when only reading to the end tells.</summary>
    public int? Count { get; private set; }
    /// <summary>Items read so far.</summary>
    public int Loaded { get; private set; }
    public bool HasMore => opened && Unsupported is null && !finished;

    /// <summary>Finds where the items are kept. Reads the collection's own members, and those of what it wraps.</summary>
    public async Task OpenAsync(CancellationToken cancellationToken)
    {
        if (opened) return;
        var reference = collection.Reference;
        int? outerCount = null;
        for (var depth = 0; depth < MaxDepth && reference > 0; depth++)
        {
            var children = await source.ReadChildrenAsync(reference, 0, PageSize, cancellationToken);
            if (children.Any(IsIndexed))
            {
                layout = Layout.Direct;
                store = reference;
                Count = depth == 0 ? ArrayLength(collection.Value) ?? IntOf(children, "Count") : IntOf(children, "Count") ?? outerCount;
                limit = Count ?? -1;
                opened = true;
                finished = Count == 0;
                return;
            }
            var count = IntOf(children, "Count") ?? outerCount;
            if (Find(children, EntryStores, array: true) is { } entries)
            {
                layout = Layout.Entries;
                store = entries.Reference;
                limit = IntOf(children, "_count", "count") ?? ArrayLength(entries.Value) ?? -1;
                Count = count ?? (limit >= 0 ? limit - (IntOf(children, "_freeCount", "freeCount") ?? 0) : null);
                // Known before any page is read: the table fixes its columns from the first page, which may be all removed slots.
                IsDictionary = await HasKeysAsync(entries, cancellationToken);
                opened = true;
                finished = limit == 0 || Count == 0;
                return;
            }
            if (Find(children, ArrayStores, array: true) is { } items)
            {
                layout = Layout.Array;
                store = items.Reference;
                capacity = ArrayLength(items.Value) ?? -1;
                limit = IntOf(children, Sizes) ?? count ?? capacity;
                head = IntOf(children, "_head", "head") ?? 0;
                if (limit < 0 || (head > 0 && capacity < 0)) break;
                Count = limit;
                opened = true;
                finished = limit == 0;
                return;
            }
            if (Find(children, Wrapped, array: false) is not { } inner) break;
            outerCount = count;
            reference = inner.Reference;
        }
        opened = true;
        Unsupported = "The items of this " + ShortType(collection.Type) + " cannot be read from its fields: it may compute them as it is enumerated, or keep them linked or in a tree. "
            + "The viewer does not run the program's code to list them. Expand the value in the tree to see what the debugger shows.";
    }

    /// <summary>The next page of items, with the members of object items; empty once there are no more.</summary>
    public async Task<IReadOnlyList<DebugVisualiserItem>> ReadPageAsync(CancellationToken cancellationToken)
    {
        if (!opened) await OpenAsync(cancellationToken);
        if (!HasMore) return [];
        var items = layout switch
        {
            Layout.Direct => await ReadDirectAsync(cancellationToken),
            Layout.Array => await ReadArrayAsync(cancellationToken),
            _ => await ReadEntriesAsync(cancellationToken)
        };
        Loaded += items.Count;
        if (Count is { } total && Loaded >= total) finished = true;
        return items;
    }

    private async Task<IReadOnlyList<DebugVisualiserItem>> ReadDirectAsync(CancellationToken cancellationToken)
    {
        var count = limit >= 0 ? Math.Min(PageSize, limit - position) : PageSize;
        var children = count <= 0 ? [] : await source.ReadChildrenAsync(store, position, count, cancellationToken);
        position += children.Count;
        var indexed = children.Where(IsIndexed).ToArray();
        // A short page, or one with nothing listed by index (the debugger's own extra rows at the end), is the last.
        if (children.Count < count || indexed.Length == 0 || limit >= 0 && position >= limit) finished = true;
        return await WithMembersAsync(indexed.Select((value, offset) => (Loaded + offset, value)), cancellationToken);
    }

    private async Task<IReadOnlyList<DebugVisualiserItem>> ReadArrayAsync(CancellationToken cancellationToken)
    {
        var count = Math.Min(PageSize, limit - position);
        var read = new List<(int, DebugVisualiserValue)>(count);
        // A queue keeps its items from _head, wrapping round to the start of the array.
        var physical = capacity > 0 ? (head + position) % capacity : position;
        var first = capacity > 0 ? Math.Min(count, capacity - physical) : count;
        (int Start, int Length)[] ranges = first < count ? [(physical, first), (0, count - first)] : [(physical, count)];
        foreach (var (start, length) in ranges)
        {
            var values = await source.ReadChildrenAsync(store, start, length, cancellationToken);
            foreach (var value in values.Where(IsIndexed)) read.Add((position + read.Count, value));
            if (values.Count < length)
            {
                finished = true;
                break;
            }
        }
        position += count;
        if (position >= limit) finished = true;
        return await WithMembersAsync(read, cancellationToken);
    }

    private async Task<IReadOnlyList<DebugVisualiserItem>> ReadEntriesAsync(CancellationToken cancellationToken)
    {
        var count = limit >= 0 ? Math.Min(PageSize, limit - position) : PageSize;
        var entries = await source.ReadChildrenAsync(store, position, count, cancellationToken);
        position += entries.Count;
        if (entries.Count < count || limit >= 0 && position >= limit) finished = true;
        var items = new List<DebugVisualiserItem>(entries.Count);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Reference <= 0) continue;
            var parts = await source.ReadChildrenAsync(entry.Reference, 0, 8, cancellationToken);
            // A free slot links the free list through "next" below -1; a used one ends its bucket's chain at -1 or points on.
            if (IntOf(parts, "next", "Next", "_next") is < -1) continue;
            var key = Find(parts, ["key", "Key"]);
            var value = Find(parts, ["value", "Value"]);
            if (value is null) continue;
            // A set's items are objects as often as a list's; a dictionary's table has only Key and Value.
            var members = IsDictionary || value.IsPrimitive ? [] : await source.ReadChildrenAsync(value.Reference, 0, MemberLimit, cancellationToken);
            items.Add(new(Loaded + items.Count, value, key, members));
        }
        return items;
    }

    /// <summary>
    /// Whether the slots hold keys: every slot has the key field, used or removed, so the first one tells. With no slot
    /// to read, the array's type does.
    /// </summary>
    private async Task<bool> HasKeysAsync(DebugVisualiserValue entries, CancellationToken cancellationToken)
    {
        if (await source.ReadChildrenAsync(entries.Reference, 0, 1, cancellationToken) is [{ Reference: > 0 } slot])
            return Find(await source.ReadChildrenAsync(slot.Reference, 0, 8, cancellationToken), ["key", "Key"]) is not null;
        return entries.Type.Contains("Dictionary<", StringComparison.Ordinal);
    }

    /// <summary>Reads the members of each item that is an object, one request each; strings, numbers and nulls have none.</summary>
    private async Task<IReadOnlyList<DebugVisualiserItem>> WithMembersAsync(IEnumerable<(int Index, DebugVisualiserValue Value)> values, CancellationToken cancellationToken)
    {
        var items = new List<DebugVisualiserItem>();
        foreach (var (index, value) in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var members = value.IsPrimitive ? [] : await source.ReadChildrenAsync(value.Reference, 0, MemberLimit, cancellationToken);
            items.Add(new(index, value, null, members));
        }
        return items;
    }

    private static bool IsIndexed(DebugVisualiserValue value) => value.Name.Length > 2 && value.Name[0] == '[' && value.Name[^1] == ']';

    private static DebugVisualiserValue? Find(IReadOnlyList<DebugVisualiserValue> children, string[] names, bool? array = null)
    {
        foreach (var name in names)
            foreach (var child in children)
                if (child.Name == name && (array is null || child.Reference > 0 && IsArrayType(child.Type) == array)) return child;
        return null;
    }

    private static bool IsArrayType(string type) => type.TrimEnd().EndsWith(']');

    private static int? IntOf(IReadOnlyList<DebugVisualiserValue> children, params string[] names)
    {
        foreach (var name in names)
            foreach (var child in children)
                if (child.Name == name && int.TryParse(child.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)) return number;
        return null;
    }

    /// <summary>The length netcoredbg prints for a one-dimensional array, as in <c>{int[16]}</c>; null for anything else.</summary>
    public static int? ArrayLength(string value)
    {
        var text = value.Trim();
        if (!text.EndsWith("]}", StringComparison.Ordinal)) return null;
        var open = text.LastIndexOf('[');
        return open > 0 && int.TryParse(text.AsSpan(open + 1, text.Length - open - 3), NumberStyles.None, CultureInfo.InvariantCulture, out var length) ? length : null;
    }

    private static string ShortType(string type)
    {
        var generic = type.IndexOf('<', StringComparison.Ordinal);
        var plain = generic < 0 ? type : type[..generic];
        var dot = plain.LastIndexOf('.');
        return (dot < 0 ? type : type[(dot + 1)..]).Trim() is { Length: > 0 } name ? name : "value";
    }
}
