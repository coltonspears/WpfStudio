using System.Globalization;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.DebugVisualiser;
using WpfStudio.Contracts;
using WpfStudio.Core.Debugging.DebugVisualiser;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The value visualiser overlay as the Debugger pane's View button opens it, over a fake debugger that lists children
/// the way netcoredbg does: a string as text, JSON laid out, a list read 100 items at a time, copying, and closing when
/// the program moves on.
/// </summary>
public sealed class DebugVisualiserViewModelTests
{
    [Fact]
    public async Task AStringRowOpensTheTextVisualiserWithTheRealText()
    {
        var (visualiser, host, messenger) = Create();
        var source = new FakeSource();

        messenger.Send(new DebugVisualiserMessage(new("message", "\"line one\\nsays \\\"two\\\"\\tand C:\\\\temp\"", "string", 0, "message"), DebugVisualiserKind.Text, source));

        Assert.True(visualiser.IsOpen);
        Assert.True(host.OverlayOpen);
        var text = await WaitForAsync(() => visualiser.Text);
        await text.Formatting;
        Assert.Equal(("message", "string"), (visualiser.Title, visualiser.TypeName));
        Assert.True(visualiser.IsTextShown);
        Assert.False(visualiser.CanGoBack);
        Assert.Equal("line one\nsays \"two\"\tand C:\\temp", text.Value);
        Assert.Equal(DebugVisualiserTextFormat.Text, text.SelectedFormat.Format);
        Assert.Equal(text.Value, text.Shown);
        Assert.True(text.ShowLineNumbers);
        Assert.False(text.IsCut);
        Assert.Equal("", text.CutNote);
        Assert.Equal("31 characters · 2 lines", text.Summary);

        text.CopyCommand.Execute(null);
        Assert.Equal(text.Value, host.Desktop.Copied[^1]);
        text.CopyAsLiteralCommand.Execute(null);
        Assert.Equal("\"line one\\nsays \\\"two\\\"\\tand C:\\\\temp\"", host.Desktop.Copied[^1]);
        Assert.Equal("Copied as a C# string literal.", text.Notice);
        host.Desktop.ClipboardBusy = true;
        text.CopyCommand.Execute(null);
        Assert.Equal("The clipboard is in use by another application. Try again.", text.Notice);
        Assert.Empty(source.Evaluated); // The whole string was in the listing: nothing is evaluated again.
    }

    [Fact]
    public async Task JsonIsDetectedAndLaidOut()
    {
        var (visualiser, _, _) = Create();
        const string raw = "\"{\\\"id\\\":7,\\\"tags\\\":[\\\"a\\\",\\\"b\\\"]}\"";

        await visualiser.OpenAsync(new("json", raw, "string", 0, "json"), DebugVisualiserKind.Text, new FakeSource());

        var text = visualiser.Text!;
        await text.Formatting;
        Assert.Equal(DebugVisualiserTextFormat.Json, text.SelectedFormat.Format);
        Assert.Equal("{\n  \"id\": 7,\n  \"tags\": [\n    \"a\",\n    \"b\"\n  ]\n}", text.Shown);
        Assert.Equal("json", text.Language);
        Assert.Equal("", text.FormatError);

        text.SelectedFormat = text.Formats.Single(choice => choice.Format == DebugVisualiserTextFormat.Raw);
        await text.Formatting;
        Assert.Equal(raw, text.Shown);
        Assert.Equal("text", text.Language);

        text.SelectedFormat = text.Formats.Single(choice => choice.Format == DebugVisualiserTextFormat.Xml);
        await text.Formatting;
        Assert.StartsWith("Not valid XML at line 1, column 1", text.FormatError);
        Assert.Equal(text.Value, text.Shown); // Still shown, unformatted.
    }

    [Fact]
    public async Task InvalidJsonSaysWhereAndStillShowsTheText()
    {
        var (visualiser, _, _) = Create();
        await visualiser.OpenAsync(new("body", "\"{\\\"a\\\": 1,}x\"", "string", 0, "body"), DebugVisualiserKind.Text, new FakeSource());

        var text = visualiser.Text!;
        await text.Formatting;
        Assert.Equal(DebugVisualiserTextFormat.Text, text.SelectedFormat.Format); // Ends in "x", so not picked as JSON.
        text.SelectedFormat = text.Formats.Single(choice => choice.Format == DebugVisualiserTextFormat.Json);
        await text.Formatting;
        Assert.StartsWith("Not valid JSON at line 1, column ", text.FormatError);
        Assert.Equal("{\"a\": 1,}x", text.Shown);
    }

    [Fact]
    public async Task AStringPrintedInPartIsEvaluatedAgainForTheWholeOfIt()
    {
        var (visualiser, _, _) = Create();
        var source = new FakeSource { Evaluation = "\"the whole text\"" };
        await visualiser.OpenAsync(new("text", "\"the who…", "string", 0, "order.Text"), DebugVisualiserKind.Text, source);
        Assert.Equal(["order.Text"], source.Evaluated);
        Assert.Equal(("the whole text", false), (visualiser.Text!.Value, visualiser.Text.IsCut));

        // An adapter that cuts the evaluation too: what there is is shown, and says it is not all.
        var cutting = new FakeSource { Evaluation = "\"the who…" };
        await visualiser.OpenAsync(new("text", "\"the who…", "string", 0, "order.Text"), DebugVisualiserKind.Text, cutting);
        Assert.True(visualiser.Text!.IsCut);
        Assert.Equal("the who", visualiser.Text.Value);
        Assert.Contains("returned only the first 7 characters", visualiser.Text.CutNote);
    }

    [Fact]
    public async Task AListRowIsReadAHundredItemsAtATime()
    {
        var (visualiser, _, _) = Create();
        var source = new FakeSource();
        var list = source.List("numbers", 250);

        await visualiser.OpenAsync(list, DebugVisualiserKind.Table, source);

        var table = visualiser.Table!;
        Assert.True(visualiser.IsTableShown);
        Assert.False(visualiser.IsLoading);
        Assert.Equal(["#", "Value"], table.Columns);
        Assert.Equal(100, table.Rows.Count);
        Assert.True(table.HasMore);
        Assert.True(table.LoadMoreCommand.CanExecute(null));
        Assert.StartsWith("100 of 250 items read", table.Summary);
        await table.LoadMoreCommand.ExecuteAsync(null);
        Assert.Equal(200, table.Rows.Count);
        await table.LoadMoreCommand.ExecuteAsync(null);
        Assert.Equal(250, table.Rows.Count);
        Assert.False(table.HasMore);
        Assert.False(table.LoadMoreCommand.CanExecute(null));
        Assert.All(source.Requests, request => Assert.True(request.Count <= 100));
        Assert.Equal("249", table.Rows[^1].Cells[0].Text);
        Assert.Equal("2490", table.Rows[^1].Cells[1].Text);
    }

    [Fact]
    public async Task TheTableSortsFiltersCopiesAndExportsTheRowsShown()
    {
        var (visualiser, host, _) = Create();
        var source = new FakeSource();
        var orders = source.Orders("orders", ("Ann", 30, "=HYPERLINK(\"x\")"), ("bob", 5, "fine"), ("Cy", 120, "long\nnote"));
        await visualiser.OpenAsync(orders, DebugVisualiserKind.Table, source);
        var table = visualiser.Table!;
        Assert.Equal(["#", "Name", "Total", "Note"], table.Columns);

        table.SortBy(2);
        Assert.Equal(["5", "30", "120"], table.Rows.Select(row => row.Cells[2].Text));
        table.SortBy(2);
        Assert.True(table.SortDescending);
        Assert.Equal(["120", "30", "5"], table.Rows.Select(row => row.Cells[2].Text));

        table.Filter = "o";
        Assert.Equal(["Cy", "bob"], table.Rows.Select(row => row.Cells[1].Text));
        Assert.Contains("2 match the filter", table.Summary);
        table.CopyCommand.Execute(null);
        Assert.Equal("#\tName\tTotal\tNote\r\n2\tCy\t120\tlong note\r\n1\tbob\t5\tfine\r\n", host.Desktop.Copied[^1]);
        Assert.Equal("Copied 2 rows.", table.Notice);

        table.Filter = "";
        var path = Path.Combine(Path.GetTempPath(), "WpfStudio-Visualiser-" + Guid.NewGuid().ToString("N") + ".csv");
        host.Dialogs.SavePaths.Enqueue(path);
        try
        {
            await table.ExportCommand.ExecuteAsync(null);
            var csv = await File.ReadAllTextAsync(path);
            Assert.Equal("\"#\",\"Name\",\"Total\",\"Note\"\r\n\"2\",\"Cy\",\"120\",\"long\nnote\"\r\n\"0\",\"Ann\",\"30\",\"'=HYPERLINK(\"\"x\"\")\"\r\n\"1\",\"bob\",\"5\",\"fine\"\r\n", csv);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, (await File.ReadAllBytesAsync(path))[..3]);
            Assert.StartsWith("Exported 3 rows to ", table.Notice);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ASetWhoseFirstPageIsAllRemovedSlotsTakesItsColumnsFromTheItemsAfter()
    {
        var (visualiser, _, _) = Create();
        var source = new FakeSource();
        var removed = Enumerable.Range(0, 100).Select(i => source.Add($"[{i}]", "Entry", new("Next", "-5", "int", 0), new("Value", "null", "Shop.Order", 0))).ToList();
        var order = source.Add("Value", "Shop.Order", new("Name", "\"Ann\"", "string", 0), new("Total", "30", "int", 0)) with { Value = "{Shop.Order}" };
        removed.Add(source.Add("[100]", "Entry", new("Next", "-1", "int", 0), order));
        var entries = source.Add("_entries", "System.Collections.Generic.HashSet<Shop.Order>.Entry[]", [.. removed]) with { Value = "{System.Collections.Generic.HashSet<Shop.Order>.Entry[101]}" };
        var set = source.Add("orders", "System.Collections.Generic.HashSet<Shop.Order>", entries, new("_count", "101", "int", 0), new("_freeCount", "100", "int", 0));

        await visualiser.OpenAsync(set, DebugVisualiserKind.Table, source);
        var table = visualiser.Table!;
        // The first hundred slots held nothing to show, so they say nothing about the columns yet.
        Assert.Empty(table.Rows);
        Assert.Empty(table.Columns);
        Assert.True(table.HasMore);
        await table.LoadMoreCommand.ExecuteAsync(null);
        Assert.Equal(["#", "Name", "Total"], table.Columns);
        Assert.Equal(["0", "Ann", "30"], Assert.Single(table.Rows).Cells.Select(cell => cell.Text));
    }

    [Fact]
    public async Task DoubleClickingATextCellOpensItAndBackReturnsToTheTable()
    {
        var (visualiser, _, _) = Create();
        var source = new FakeSource();
        await visualiser.OpenAsync(source.Orders("orders", ("Ann", 1, "{\"k\":1}")), DebugVisualiserKind.Table, source);
        var table = visualiser.Table!;

        await table.OpenCellCommand.ExecuteAsync(table.Rows[0].Cells[2]); // A number: nothing to open.
        Assert.Null(visualiser.Text);
        await table.OpenCellCommand.ExecuteAsync(table.Rows[0].Cells[3]);
        var text = visualiser.Text!;
        await text.Formatting;
        Assert.True(visualiser.CanGoBack);
        Assert.False(visualiser.IsTableShown);
        Assert.Equal("{\n  \"k\": 1\n}", text.Shown);
        visualiser.BackCommand.Execute(null);
        Assert.Null(visualiser.Text);
        Assert.Same(table, visualiser.Table);
        Assert.True(visualiser.IsTableShown);
    }

    [Fact]
    public async Task ACollectionItCannotReadSaysWhy()
    {
        var (visualiser, _, _) = Create();
        var source = new FakeSource();
        var query = source.Add("query", "System.Linq.Enumerable.SelectListIterator<int, int>", new DebugVisualiserValue("Static members", "", "", 0));
        await visualiser.OpenAsync(query, DebugVisualiserKind.Table, source);
        Assert.Contains("does not run the program's code", visualiser.Table!.Unsupported);
        Assert.Empty(visualiser.Table.Rows);
        Assert.False(visualiser.Table.HasMore);
    }

    [Fact]
    public async Task ContinuingTheProgramClosesTheVisualiserAndSaysWhy()
    {
        var (visualiser, host, _) = Create();
        var source = new FakeSource();
        await visualiser.OpenAsync(source.List("numbers", 3), DebugVisualiserKind.Table, source);
        Assert.True(visualiser.IsOpen);

        source.Expire("the program ran on since the value was read");

        Assert.False(visualiser.IsOpen);
        Assert.False(host.OverlayOpen);
        Assert.Null(visualiser.Table);
        Assert.Equal("Closed the value viewer because the program ran on since the value was read. Pause again and choose View to see the value now.", host.Status);
        Assert.True(source.Disposed);

        // Closed by the user, a later stop says nothing.
        var next = new FakeSource();
        await visualiser.OpenAsync(new("s", "\"x\"", "string", 0, "s"), DebugVisualiserKind.Text, next);
        host.Status = "";
        visualiser.CloseCommand.Execute(null);
        next.Expire("the debugging session ended");
        Assert.Equal("", host.Status);
    }

    [Fact]
    public async Task TheShellOpensTheVisualiserTheDebuggerAsksFor()
    {
        await using var test = new ShellTestContext();
        var visualiser = test.Shell.DebugVisualiser;
        Assert.False(visualiser.IsOpen);

        test.Shell.Messenger.Send(new DebugVisualiserMessage(new("path", "\"C:\\\\work\\\\a.txt\"", "string", 0, "path"), DebugVisualiserKind.Text, new FakeSource()));

        Assert.True(visualiser.IsOpen);
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        Assert.Equal("C:\\work\\a.txt", (await WaitForAsync(() => visualiser.Text)).Value);
        visualiser.CloseCommand.Execute(null);
        Assert.False(visualiser.IsOpen);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
    }

    private static (DebugVisualiserViewModel Visualiser, FakeHost Host, IMessenger Messenger) Create()
    {
        var host = new FakeHost();
        var messenger = new StrongReferenceMessenger();
        return (new DebugVisualiserViewModel(host, messenger), host, messenger);
    }

    private static async Task<T> WaitForAsync<T>(Func<T?> read) where T : class
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (read() is null)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The visualiser did not show the value.");
            await Task.Delay(10);
        }
        return read()!;
    }

    private sealed class FakeHost : IDebugVisualiserHost
    {
        public FakeDesktop Desktop { get; } = new();
        public FakeDialogs Dialogs { get; } = new();
        public string Status { get; set; } = "";
        public bool OverlayOpen { get; private set; }
        public IClipboardService Clipboard => Desktop;
        public IFileDialogService Files => Dialogs;
        public void ReportStatus(string status) => Status = status;
        public void VisualiserOverlayChanged(bool isOpen) => OverlayOpen = isOpen;
    }

    /// <summary>A debugger at one stop: lists the children it was given, a page at a time, and can be told the program moved on.</summary>
    private sealed class FakeSource : IDebugVisualiserSource, IDisposable
    {
        private readonly Dictionary<int, DebugVisualiserValue[]> children = [];
        private int next = 100;
        public List<(int Reference, int Start, int Count)> Requests { get; } = [];
        public List<string> Evaluated { get; } = [];
        public string? Evaluation { get; init; }
        public bool Disposed { get; private set; }
        public bool IsCurrent { get; private set; } = true;
        public event Action<string>? Expired;

        public DebugVisualiserValue Add(string name, string type, params DebugVisualiserValue[] members)
        {
            var reference = next++;
            children[reference] = members;
            return new(name, "{" + type + "}", type, reference, name);
        }

        /// <summary>A List&lt;int&gt; as netcoredbg lists it: _items with room to spare, _size, then the properties.</summary>
        public DebugVisualiserValue List(string name, int count)
        {
            var items = Add("_items", "int[]", [.. Enumerable.Range(0, count + 6).Select(i => new DebugVisualiserValue($"[{i}]", (i * 10).ToString(CultureInfo.InvariantCulture), "int", 0, $"{name}._items[{i}]"))]);
            return Add(name, "System.Collections.Generic.List<int>", items with { Value = $"{{int[{count + 6}]}}" }, new("_size", count.ToString(CultureInfo.InvariantCulture), "int", 0), new("_version", "1", "int", 0), new("Count", count.ToString(CultureInfo.InvariantCulture), "int", 0));
        }

        /// <summary>A Shop.Order[] whose orders have a private field, a name, a total and a note.</summary>
        public DebugVisualiserValue Orders(string name, params (string Name, int Total, string Note)[] orders)
        {
            var items = orders.Select((order, index) => Add($"[{index}]", "Shop.Order",
                new("_id", "1", "int", 0), new("Name", "\"" + order.Name + "\"", "string", 0), new("Total", order.Total.ToString(CultureInfo.InvariantCulture), "int", 0),
                new("Note", DebugVisualiserLiteral.ToCSharpLiteral(order.Note), "string", 0, $"{name}[{index}].Note")) with { Value = "{Shop.Order}" }).ToArray();
            return Add(name, "Shop.Order[]", items) with { Value = $"{{Shop.Order[{orders.Length}]}}" };
        }

        public Task<IReadOnlyList<DebugVisualiserValue>> ReadChildrenAsync(int reference, int start, int count, CancellationToken cancellationToken)
        {
            if (!IsCurrent) throw new InvalidOperationException("The program has moved on.");
            Requests.Add((reference, start, count));
            return Task.FromResult<IReadOnlyList<DebugVisualiserValue>>([.. children.GetValueOrDefault(reference, []).Skip(start).Take(count)]);
        }

        public Task<DebugVisualiserValue> EvaluateAsync(string expression, CancellationToken cancellationToken)
        {
            Evaluated.Add(expression);
            return Evaluation is null ? throw new InvalidOperationException("Not evaluable.") : Task.FromResult(new DebugVisualiserValue(expression, Evaluation, "string", 0, expression));
        }

        public void Expire(string reason)
        {
            IsCurrent = false;
            Expired?.Invoke(reason);
        }

        public void Dispose() => Disposed = true;
    }
}
