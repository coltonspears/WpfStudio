using WpfStudio.Core.Debugging.DebugVisualiser;

namespace WpfStudio.Core.Tests;

/// <summary>
/// Reading collections a page at a time from the members netcoredbg lists (fields, then properties, then "Static members"),
/// and the table, tab-separated and CSV text built from them.
/// </summary>
public sealed class DebugVisualiserTableTests
{
    [Fact]
    public async Task AnArrayIsReadByIndexAHundredAtATime()
    {
        var source = new FakeSource();
        var array = source.Add("numbers", "int[]", Enumerable.Range(0, 250).Select(i => Value($"[{i}]", (i * 10).ToString(System.Globalization.CultureInfo.InvariantCulture), "int")).ToArray());
        var reader = new DebugVisualiserCollectionReader(source, array with { Value = "{int[250]}" });

        var first = await reader.ReadPageAsync(CancellationToken.None);
        Assert.Equal(100, first.Count);
        Assert.Equal(250, reader.Count);
        Assert.True(reader.HasMore);
        Assert.Equal((0, "0"), (first[0].Index, first[0].Value.Value));
        Assert.Equal((99, "990"), (first[^1].Index, first[^1].Value.Value));
        var second = await reader.ReadPageAsync(CancellationToken.None);
        var third = await reader.ReadPageAsync(CancellationToken.None);
        Assert.Equal((100, 50), (second.Count, third.Count));
        Assert.Equal((249, "2490"), (third[^1].Index, third[^1].Value.Value));
        Assert.False(reader.HasMore);
        Assert.Equal(250, reader.Loaded);
        Assert.Empty(await reader.ReadPageAsync(CancellationToken.None));
        // Never more than a page per request, and never past the end.
        Assert.All(source.Requests.Where(request => request.Reference == array.Reference), request => Assert.True(request.Count <= 100));
        Assert.Equal([(array.Reference, 0, 100), (array.Reference, 100, 100), (array.Reference, 200, 50)], source.Requests.Where(r => r.Reference == array.Reference).Skip(1));
    }

    [Fact]
    public async Task AListIsReadFromTheFirstSizeItemsOfItsArray()
    {
        var source = new FakeSource();
        // A List<int> of 3 with room for 4: the fourth slot is not an item.
        var items = source.Add("_items", "int[]", Value("[0]", "5", "int"), Value("[1]", "6", "int"), Value("[2]", "7", "int"), Value("[3]", "0", "int"));
        var list = source.Add("numbers", "System.Collections.Generic.List<int>",
            items with { Value = "{int[4]}" }, Value("_size", "3", "int"), Value("_version", "3", "int"), Value("Capacity", "4", "int"), Value("Count", "3", "int"), Value("Static members", "", "", 99));
        var reader = new DebugVisualiserCollectionReader(source, list);

        var page = await reader.ReadPageAsync(CancellationToken.None);
        Assert.Equal(["5", "6", "7"], page.Select(item => item.Value.Value));
        Assert.Equal(3, reader.Count);
        Assert.False(reader.HasMore);
        Assert.Null(reader.Unsupported);
        Assert.Contains((items.Reference, 0, 3), source.Requests);
    }

    [Fact]
    public async Task AMillionItemListIsNeverReadWhole()
    {
        var source = new FakeSource { GeneratedLength = 1_000_000 };
        var items = source.Add("_items", "int[]");
        var list = source.Add("big", "System.Collections.Generic.List<int>", items with { Value = "{int[1048576]}" }, Value("_size", "1000000", "int"), Value("Count", "1000000", "int"));
        var reader = new DebugVisualiserCollectionReader(source, list);

        Assert.Equal(100, (await reader.ReadPageAsync(CancellationToken.None)).Count);
        Assert.Equal(100, (await reader.ReadPageAsync(CancellationToken.None)).Count);
        Assert.Equal(1_000_000, reader.Count);
        Assert.Equal(200, reader.Loaded);
        Assert.True(reader.HasMore);
        Assert.Equal(200, source.Requests.Where(r => r.Reference == items.Reference).Sum(r => r.Count));
    }

    [Fact]
    public async Task ObjectItemsAreReadWithTheirMembers()
    {
        var source = new FakeSource();
        var first = source.Add("[0]", "Shop.Order", Value("_note", "\"internal\"", "string"), Value("Id", "1", "int"), Value("Customer", "\"Ann\"", "string"), Value("Total", "9.5", "decimal"));
        var second = source.Add("[1]", "Shop.Order", Value("Id", "2", "int"), Value("Customer", "\"Bob \\\"B\\\"\"", "string"), Value("Total", "12", "decimal"), Value("Lines", "{System.Collections.Generic.List<Shop.Line>}", "System.Collections.Generic.List<Shop.Line>", 77));
        var items = source.Add("_items", "Shop.Order[]", first with { Value = "{Shop.Order}" }, second with { Value = "{Shop.Order}" }, Value("[2]", "null", "Shop.Order"));
        var list = source.Add("orders", "System.Collections.Generic.List<Shop.Order>", items with { Value = "{Shop.Order[4]}" }, Value("_size", "3", "int"));
        var reader = new DebugVisualiserCollectionReader(source, list);

        var page = await reader.ReadPageAsync(CancellationToken.None);
        Assert.Equal(3, page.Count);
        Assert.Empty(page[2].Members);
        var columns = DebugVisualiserTable.Columns(page, reader.IsDictionary);
        // Index, then Value because one item is null, then the public members in the order the debugger gave them.
        Assert.Equal(["#", "Value", "Id", "Customer", "Total", "Lines"], columns);
        var rows = page.Select(item => DebugVisualiserTable.Row(item, columns)).ToArray();
        Assert.Equal(["0", "{Shop.Order}", "1", "Ann", "9.5", ""], rows[0].Cells.Select(cell => cell.Text));
        Assert.Equal(["1", "{Shop.Order}", "2", "Bob \"B\"", "12", "{System.Collections.Generic.List<Shop.Line>}"], rows[1].Cells.Select(cell => cell.Text));
        Assert.Equal(["2", "null", "", "", "", ""], rows[2].Cells.Select(cell => cell.Text));
        Assert.True(rows[1].Cells[3].IsString);
        Assert.False(rows[1].Cells[2].IsString);
        Assert.True(rows[1].Matches("bob"));
        Assert.False(rows[0].Matches("bob"));
    }

    [Fact]
    public async Task AnObservableCollectionIsReadThroughTheListItWraps()
    {
        var source = new FakeSource();
        var array = source.Add("_items", "string[]", Value("[0]", "\"a\"", "string"), Value("[1]", "\"b\\nc\"", "string"));
        var inner = source.Add("items", "System.Collections.Generic.List<string>", array with { Value = "{string[2]}" }, Value("_size", "2", "int"), Value("Count", "2", "int"));
        var collection = source.Add("names", "System.Collections.ObjectModel.ObservableCollection<string>",
            inner with { Value = "{System.Collections.Generic.List<string>}" }, Value("_monitor", "null", "System.Collections.ObjectModel.ObservableCollection<string>.SimpleMonitor"), Value("Count", "2", "int"));
        var reader = new DebugVisualiserCollectionReader(source, collection);

        var page = await reader.ReadPageAsync(CancellationToken.None);
        var columns = DebugVisualiserTable.Columns(page, false);
        Assert.Equal(["#", "Value"], columns);
        Assert.Equal(["a", "b\nc"], page.Select(item => DebugVisualiserTable.Row(item, columns).Cells[1].Text));
        Assert.Equal("b c", DebugVisualiserTable.Row(page[1], columns).Cells[1].Display);
        Assert.Equal(2, reader.Count);
    }

    [Fact]
    public async Task AQueueIsReadFromItsHeadWrappingRound()
    {
        var source = new FakeSource();
        // Capacity 4, head at 2, three items: slots 2, 3, then 0.
        var array = source.Add("_array", "int[]", Value("[0]", "30", "int"), Value("[1]", "0", "int"), Value("[2]", "10", "int"), Value("[3]", "20", "int"));
        var queue = source.Add("queue", "System.Collections.Generic.Queue<int>", array with { Value = "{int[4]}" }, Value("_head", "2", "int"), Value("_tail", "1", "int"), Value("_size", "3", "int"));
        var reader = new DebugVisualiserCollectionReader(source, queue);

        var page = await reader.ReadPageAsync(CancellationToken.None);
        Assert.Equal(["10", "20", "30"], page.Select(item => item.Value.Value));
        Assert.Equal([0, 1, 2], page.Select(item => item.Index));
    }

    [Fact]
    public async Task ADictionaryShowsTheKeysAndValuesOfItsUsedEntries()
    {
        var source = new FakeSource();
        var used1 = source.Add("[0]", "Entry", Value("hashCode", "11", "uint"), Value("next", "-1", "int"), Value("key", "\"one\"", "string"), Value("value", "1", "int"));
        // Removed: the free list runs through next = -3 - index.
        var free = source.Add("[1]", "Entry", Value("hashCode", "0", "uint"), Value("next", "-3", "int"), Value("key", "null", "string"), Value("value", "0", "int"));
        var used2 = source.Add("[2]", "Entry", Value("hashCode", "12", "uint"), Value("next", "0", "int"), Value("key", "\"three\"", "string"), Value("value", "3", "int"));
        var unusedTail = source.Add("[3]", "Entry", Value("next", "0", "int"), Value("key", "null", "string"), Value("value", "0", "int"));
        var entries = source.Add("_entries", "System.Collections.Generic.Dictionary<string, int>.Entry[]", used1, free, used2, unusedTail);
        var dictionary = source.Add("map", "System.Collections.Generic.Dictionary<string, int>",
            Value("_buckets", "{int[3]}", "int[]", 500), entries with { Value = "{System.Collections.Generic.Dictionary<string, int>.Entry[4]}" },
            Value("_count", "3", "int"), Value("_freeList", "1", "int"), Value("_freeCount", "1", "int"), Value("Count", "2", "int"));
        var reader = new DebugVisualiserCollectionReader(source, dictionary);

        var page = await reader.ReadPageAsync(CancellationToken.None);
        Assert.True(reader.IsDictionary);
        Assert.Equal(2, reader.Count);
        var columns = DebugVisualiserTable.Columns(page, reader.IsDictionary);
        Assert.Equal(["Key", "Value"], columns);
        Assert.Equal([["one", "1"], ["three", "3"]], page.Select(item => DebugVisualiserTable.Row(item, columns).Cells.Select(cell => cell.Text).ToArray()));
        Assert.False(reader.HasMore);
        // Only the first _count slots are read: the unused tail is never asked for.
        Assert.DoesNotContain(source.Requests, request => request.Reference == unusedTail.Reference);
    }

    [Fact]
    public async Task AHashSetShowsItsValues()
    {
        var source = new FakeSource();
        var entry = source.Add("[0]", "Entry", Value("HashCode", "5", "int"), Value("Next", "-1", "int"), Value("Value", "\"x\"", "string"));
        var entries = source.Add("_entries", "System.Collections.Generic.HashSet<string>.Entry[]", entry);
        var set = source.Add("set", "System.Collections.Generic.HashSet<string>", entries with { Value = "{…Entry[1]}" }, Value("_count", "1", "int"));
        var reader = new DebugVisualiserCollectionReader(source, set);

        var page = await reader.ReadPageAsync(CancellationToken.None);
        Assert.False(reader.IsDictionary);
        Assert.Equal(["#", "Value"], DebugVisualiserTable.Columns(page, false));
        Assert.Equal("x", DebugVisualiserTable.Row(Assert.Single(page), ["#", "Value"]).Cells[1].Text);
    }

    [Fact]
    public async Task ADictionaryWhoseFirstHundredSlotsWereRemovedIsStillReadAsKeysAndValues()
    {
        var source = new FakeSource();
        var slots = Enumerable.Range(0, 100).Select(i => source.Add($"[{i}]", "Entry", Value("next", (-3 - i - 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "int"), Value("key", "null", "string"), Value("value", "0", "int")))
            .Append(source.Add("[100]", "Entry", Value("next", "-1", "int"), Value("key", "\"kept\"", "string"), Value("value", "7", "int"))).ToArray();
        var entries = source.Add("_entries", "System.Collections.Generic.Dictionary<string, int>.Entry[]", slots);
        var dictionary = source.Add("map", "System.Collections.Generic.Dictionary<string, int>",
            entries with { Value = "{System.Collections.Generic.Dictionary<string, int>.Entry[101]}" }, Value("_count", "101", "int"), Value("_freeCount", "100", "int"), Value("Count", "1", "int"));
        var reader = new DebugVisualiserCollectionReader(source, dictionary);

        // The first page is all removed slots, yet the table it fixes the columns from must be a dictionary's.
        Assert.Empty(await reader.ReadPageAsync(CancellationToken.None));
        Assert.True(reader.IsDictionary);
        var columns = DebugVisualiserTable.Columns([], reader.IsDictionary);
        Assert.Equal(["Key", "Value"], columns);
        var kept = Assert.Single(await reader.ReadPageAsync(CancellationToken.None));
        Assert.Equal(["kept", "7"], DebugVisualiserTable.Row(kept, columns).Cells.Select(cell => cell.Text));
    }

    [Fact]
    public async Task AHashSetOfObjectsShowsTheirMembers()
    {
        var source = new FakeSource();
        var order = source.Add("Value", "Shop.Order", Value("Id", "4", "int"), Value("Customer", "\"Ann\"", "string"));
        var entry = source.Add("[0]", "Entry", Value("HashCode", "5", "int"), Value("Next", "-1", "int"), order with { Value = "{Shop.Order}" });
        var entries = source.Add("_entries", "System.Collections.Generic.HashSet<Shop.Order>.Entry[]", entry);
        var set = source.Add("orders", "System.Collections.Generic.HashSet<Shop.Order>", entries with { Value = "{…Entry[1]}" }, Value("_count", "1", "int"));
        var reader = new DebugVisualiserCollectionReader(source, set);

        var page = await reader.ReadPageAsync(CancellationToken.None);
        var columns = DebugVisualiserTable.Columns(page, reader.IsDictionary);
        Assert.Equal(["#", "Id", "Customer"], columns);
        Assert.Equal(["0", "4", "Ann"], DebugVisualiserTable.Row(Assert.Single(page), columns).Cells.Select(cell => cell.Text));
    }

    [Fact]
    public void MembersNamedValueOrIndexShowTheMembersNotTheItem()
    {
        // A List<KeyValuePair<string, int>>: netcoredbg lists the fields key and value, then the properties Key and Value.
        DebugVisualiserItem Pair(int index, string key, string value) => new(index, Value($"[{index}]", $"{{[{key}, {value}]}}", "System.Collections.Generic.KeyValuePair<string, int>", 40 + index), null,
            [Value("key", $"\"{key}\"", "string"), Value("value", value, "int"), Value("Key", $"\"{key}\"", "string"), Value("Value", value, "int")]);
        var pairs = new[] { Pair(0, "a", "1"), Pair(1, "b", "2") };
        var columns = DebugVisualiserTable.Columns(pairs, false);
        Assert.Equal(["#", "Key", "Value"], columns);
        Assert.Equal(["1", "b", "2"], DebugVisualiserTable.Row(pairs[1], columns).Cells.Select(cell => cell.Text));
        Assert.Contains("\"#\",\"Key\",\"Value\"\r\n\"0\",\"a\",\"1\"", DebugVisualiserDelimited.ToCsv(columns, pairs.Select(pair => DebugVisualiserTable.Row(pair, columns).Cells.Select(cell => cell.Text).ToArray()).ToArray()), StringComparison.Ordinal);

        // A member called Index is a column of its own beside the position.
        var step = new DebugVisualiserItem(0, Value("[0]", "{Step}", "Shop.Step", 60), null, [Value("Index", "7", "int"), Value("Name", "\"pack\"", "string")]);
        var stepColumns = DebugVisualiserTable.Columns([step], false);
        Assert.Equal(["#", "Index", "Name"], stepColumns);
        Assert.Equal(["0", "7", "pack"], DebugVisualiserTable.Row(step, stepColumns).Cells.Select(cell => cell.Text));
    }

    [Fact]
    public async Task ASequenceComputedOnEnumerationIsNotRead()
    {
        var source = new FakeSource();
        var query = source.Add("query", "System.Linq.Enumerable.WhereSelectListIterator<int, int>", Value("_source", "{System.Collections.Generic.List<int>}", "System.Collections.Generic.List<int>", 0), Value("Static members", "", "", 98));
        var reader = new DebugVisualiserCollectionReader(source, query);

        Assert.Empty(await reader.ReadPageAsync(CancellationToken.None));
        Assert.False(reader.HasMore);
        Assert.Contains("does not run the program's code", reader.Unsupported);
    }

    [Fact]
    public void ColumnsStopAtThirty()
    {
        var members = Enumerable.Range(0, 45).Select(i => Value("P" + i, "1", "int")).ToArray();
        var item = new DebugVisualiserItem(0, Value("[0]", "{T}", "T", 5), null, members);
        var columns = DebugVisualiserTable.Columns([item], false);
        Assert.Equal(31, columns.Count);
        Assert.Equal("#", columns[0]);
        Assert.Equal("P29", columns[^1]);
    }

    [Fact]
    public void OnlyPublicLookingMembersBecomeColumns()
    {
        var members = new[]
        {
            Value("_count", "1", "int"), Value("m_name", "x", "string"), Value("<Id>k__BackingField", "1", "int"), Value("name", "\"a\"", "string"),
            Value("Name", "\"a\"", "string"), Value("total", "1", "int"), Value("Static members", "", "", 3), Value("Id (Shop.Base)", "1", "int")
        };
        Assert.Equal(["Name", "total", "Id (Shop.Base)"], DebugVisualiserTable.PublicMembers(members).Select(member => member.Name));
    }

    [Theory]
    [InlineData("2", "10", -1)]
    [InlineData("10", "2", 1)]
    [InlineData("-1.5", "1", -1)]
    [InlineData("apple", "Banana", -1)]
    [InlineData("b", "B", 1)]
    [InlineData("", "a", 1)]
    [InlineData("a", "", -1)]
    [InlineData("", "", 0)]
    public void CellsSortAsNumbersWhenTheyAreNumbers(string left, string right, int sign) => Assert.Equal(sign, Math.Sign(DebugVisualiserTable.Compare(left, right)));

    [Fact]
    public void EmptyCellsStayLastWhenSortingDown()
    {
        Assert.True(DebugVisualiserTable.Compare("", "a", descending: true) > 0);
        Assert.True(DebugVisualiserTable.Compare("1", "2", descending: true) > 0);
    }

    [Fact]
    public void LongCellsAreShownOnOneShortLine()
    {
        var text = new string('x', 300);
        Assert.Equal(new string('x', 200) + "…", DebugVisualiserTable.OneLine(text));
        Assert.Equal("a b c", DebugVisualiserTable.OneLine("a\r\nb\tc"));
    }

    [Fact]
    public void TabSeparatedTextHasHeadersAndKeepsEachValueInItsCell()
    {
        var text = DebugVisualiserDelimited.ToTabSeparated(["Key", "Value"], [["a", "one\ttwo"], ["b", "line\r\nbreak"]]);
        Assert.Equal("Key\tValue\r\na\tone two\r\nb\tline break\r\n", text);
    }

    [Fact]
    public void CsvIsQuotedAndNeverRunsFormulas()
    {
        var text = DebugVisualiserDelimited.ToCsv(["Name", "Note"], [["Ann, B", "said \"hi\"\nthen left"], ["=1+2", "-5"], ["+SUM(A1)", "@cmd"], ["-x", "+1.5"]]);
        Assert.Equal("\"Name\",\"Note\"\r\n\"Ann, B\",\"said \"\"hi\"\"\nthen left\"\r\n\"'=1+2\",\"-5\"\r\n\"'+SUM(A1)\",\"'@cmd\"\r\n\"'-x\",\"+1.5\"\r\n", text);
    }

    [Theory]
    [InlineData("{int[16]}", 16)]
    [InlineData("{System.Collections.Generic.Dictionary<string, int>.Entry[3]}", 3)]
    [InlineData("{int[2, 3]}", null)]
    [InlineData("{Shop.Order}", null)]
    [InlineData("null", null)]
    public void ArrayLengthsAreReadFromWhatTheDebuggerPrints(string value, int? length) => Assert.Equal(length, DebugVisualiserCollectionReader.ArrayLength(value));

    private static DebugVisualiserValue Value(string name, string value, string type, int reference = 0) => new(name, value, type, reference, name);

    /// <summary>A debugger that lists the children it was given, a page at a time, and remembers every request.</summary>
    private sealed class FakeSource : IDebugVisualiserSource
    {
        private readonly Dictionary<int, DebugVisualiserValue[]> children = [];
        private int next = 1000;
        /// <summary>When set, a reference added without children lists this many integers, made up as they are asked for.</summary>
        public int GeneratedLength { get; init; }
        public List<(int Reference, int Start, int Count)> Requests { get; } = [];
        public bool IsCurrent => true;

        public event Action<string>? Expired
        {
            add { }
            remove { }
        }

        public DebugVisualiserValue Add(string name, string type, params DebugVisualiserValue[] members)
        {
            var reference = next++;
            children[reference] = members;
            return new(name, "{" + type + "}", type, reference, name);
        }

        public Task<IReadOnlyList<DebugVisualiserValue>> ReadChildrenAsync(int reference, int start, int count, CancellationToken cancellationToken)
        {
            Requests.Add((reference, start, count));
            var all = children.GetValueOrDefault(reference, []);
            if (all.Length == 0 && GeneratedLength > 0)
                return Task.FromResult<IReadOnlyList<DebugVisualiserValue>>([.. Enumerable.Range(start, Math.Max(0, Math.Min(count, GeneratedLength - start))).Select(i => Value($"[{i}]", "1", "int"))]);
            return Task.FromResult<IReadOnlyList<DebugVisualiserValue>>([.. all.Skip(start).Take(count)]);
        }

        public Task<DebugVisualiserValue> EvaluateAsync(string expression, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
