using System.Text;
using WpfStudio.Api.Testing;

namespace WpfStudio.Api.Tests;

public sealed class ApiDataRunFileTests
{
    private static ApiDataRunFile Csv(string text) => ApiDataRunFile.Parse(text, ApiDataRunFormat.Csv, "users.csv");
    private static ApiDataRunFile Json(string text) => ApiDataRunFile.Parse(text, ApiDataRunFormat.Json, "users.json");
    private static IEnumerable<string?> Values(ApiDataRunFile file, int row) => file.Rows[row].Values;

    [Fact]
    public void CsvReadsQuotedValuesWithCommasQuotesAndLineBreaksAfterAByteOrderMark()
    {
        var file = Csv("\uFEFFemail, name ,note\r\n"
            + "ann@example.com,\"Smith, Ann\",\"She said \"\"hi\"\"\"\r\n"
            + "bob@example.com,Bob,\"two\r\nlines\"\r\n"
            + "\r\n"
            + "cy@example.com,,no name\r\n"
            + "dee@example.com,D\"ee,\"\"");

        Assert.Equal(["email", "name", "note"], file.Columns);
        Assert.Equal(',', file.Separator);
        Assert.Equal(4, file.Rows.Count);
        Assert.Equal(["ann@example.com", "Smith, Ann", "She said \"hi\""], Values(file, 0));
        Assert.Equal(["bob@example.com", "Bob", "two\r\nlines"], Values(file, 1));
        // An empty value stays a value, a blank line is skipped, and a quote inside an unquoted value is kept as typed.
        Assert.Equal(["cy@example.com", "", "no name"], Values(file, 2));
        Assert.Equal(["dee@example.com", "D\"ee", ""], Values(file, 3));
        // Lines count the line break inside the quoted value and the blank line.
        Assert.Equal([2, 3, 6, 7], file.Rows.Select(row => row.Line));
        Assert.Equal([1, 2, 3, 4], file.Rows.Select(row => row.Number));
        Assert.Equal("users.csv: 4 rows, 3 columns", file.Summary);
        Assert.Empty(file.Warnings);
    }

    [Fact]
    public void CsvTakesLineFeedsSemicolonsAndTabsFromTheHeaderLine()
    {
        var lf = Csv("id,expectedStatus\n1,200\n2,404\n");
        Assert.Equal(["1|200", "2|404"], lf.Rows.Select(row => string.Join('|', row.Values)));
        Assert.Equal(1, lf.ExpectedStatusIndex);

        // A semicolon file (as spreadsheets save it in many languages) keeps the commas in its values.
        var semicolons = Csv("name;price;\"a;b\"\nPen;1,50;x\n");
        Assert.Equal(';', semicolons.Separator);
        Assert.Equal(["name", "price", "a;b"], semicolons.Columns);
        Assert.Equal(["Pen", "1,50", "x"], Values(semicolons, 0));

        var tabs = Csv("\n\nname\tcity\nAnn\tOslo, Norway\n");
        Assert.Equal('\t', tabs.Separator);
        Assert.Equal(["Ann", "Oslo, Norway"], Values(tabs, 0));
        Assert.Equal(4, tabs.Rows[0].Line);

        var single = Csv("id\n7\n8");
        Assert.Equal(["7", "8"], single.Rows.Select(row => row.Values[0]));
        Assert.Equal(-1, single.ExpectedStatusIndex);
    }

    [Theory]
    [InlineData("email,name\nann@example.com,\"Ann\n", 2, "never closed")]
    [InlineData("email,name\nann@example.com,\"Ann\"x\n", 2, "follows a closing double quote")]
    [InlineData("email,name\n\"multi\nline\",Ann\nbob@example.com,Bob,extra\n", 4, "3 values, and the first line names 2 columns")]
    [InlineData("email,name\nann@example.com\n", 2, "Leave a value empty")]
    [InlineData("email,,name\n", 1, "Column 2 has no name")]
    [InlineData("email,name,\n", 1, "remove the comma at the end of the line")]
    [InlineData("email,email\n", 1, "Two columns are named \"email\"")]
    [InlineData("", 1, "The file is empty")]
    public void MalformedCsvSaysWhichLine(string text, int line, string message)
    {
        var problem = Assert.Throws<ApiDataRunFileException>(() => Csv(text));
        Assert.Equal(line, problem.Line);
        Assert.StartsWith($"Line {line}: ", problem.Message, StringComparison.Ordinal);
        Assert.Contains(message, problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void JsonUsesFlatValuesAsTextAndNestedOnesAsCompactJson()
    {
        var file = Json("""
            [
              {"email": "ann@example.com", "age": 31, "price": 1.50, "admin": true, "manager": null},
              {"email": "bob@example.com", "address": { "city": "Oslo", "zip": "0150" }, "tags": ["a", "b"], "note": "æøå <ok>"}
            ]
            """);

        Assert.Equal(["email", "age", "price", "admin", "manager", "address", "tags", "note"], file.Columns);
        Assert.Equal(["ann@example.com", "31", "1.50", "true", "null", null, null, null], Values(file, 0));
        // An item without a property leaves that variable to the environment.
        Assert.Equal(["bob@example.com", null, null, null, null, "{\"city\":\"Oslo\",\"zip\":\"0150\"}", "[\"a\",\"b\"]", "æøå <ok>"], Values(file, 1));
        Assert.Equal([2, 3], file.Rows.Select(row => row.Line));
        Assert.Equal(2, file.Warnings.Count);
        Assert.Contains("\"address\"", file.Warnings[0], StringComparison.Ordinal);
        Assert.Contains("\"tags\"", file.Warnings[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[\n  {\"email\": \"a\"},\n  {\"email\" \"b\"}\n]", 3, "The JSON is not valid")]
    [InlineData("[\n  {\"email\": \"a\"},\n  {\"email\": \"b\"}\n", 4, "The JSON is not valid")]
    [InlineData("{\"email\": \"a\"}", 1, "This one starts with an object")]
    [InlineData("[\n  {\"email\": \"a\"},\n  \"b\"\n]", 3, "Item 2 of the list is a string")]
    [InlineData("[\n  {\" \": \"a\"}\n]", 2, "Item 1 has a property with no name")]
    [InlineData("[{\"email\": \"a\"}]\n[]", 2, "follows the end of the list")]
    [InlineData("  ", 1, "The file is empty")]
    public void MalformedJsonSaysWhichLine(string text, int line, string message)
    {
        var problem = Assert.Throws<ApiDataRunFileException>(() => Json(text));
        Assert.Equal(line, problem.Line);
        Assert.StartsWith($"Line {line}: ", problem.Message, StringComparison.Ordinal);
        Assert.Contains(message, problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RowsPastWhatOneRunSendsAreLeftOutWithAWarning()
    {
        Assert.Equal(RunOptions.MaxIterations, ApiDataRunFile.MaxRows);
        var csv = new StringBuilder("id\n");
        for (var i = 1; i <= ApiDataRunFile.MaxRows + 5; i++) csv.Append(i).Append('\n');
        var file = Csv(csv.ToString());
        Assert.Equal(ApiDataRunFile.MaxRows, file.Rows.Count);
        Assert.Equal(5, file.RowsLeftOut);
        Assert.Contains("5 more rows were left out", Assert.Single(file.Warnings), StringComparison.Ordinal);

        var json = Json("[" + string.Join(",", Enumerable.Range(0, ApiDataRunFile.MaxRows + 1).Select(i => $"{{\"id\":{i}}}")) + "]");
        Assert.Equal((ApiDataRunFile.MaxRows, 1), (json.Rows.Count, json.RowsLeftOut));
    }

    [Fact]
    public async Task FilesAreToldApartByExtensionOrFirstCharacterAndTooBigOnesAreRefused()
    {
        var folder = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiDataRun-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var json = Path.Combine(folder, "rows.txt");
            await File.WriteAllTextAsync(json, "\n [{\"id\": 1}]", new UTF8Encoding(true));
            var read = await ApiDataRunFile.ReadAsync(json);
            Assert.Equal((ApiDataRunFormat.Json, "rows.txt", "1"), (read.Format, read.Name, read.Rows[0].Values[0]));

            // A spreadsheet's UTF-16 export reads as well as UTF-8.
            var csv = Path.Combine(folder, "rows with spaces.csv");
            await File.WriteAllTextAsync(csv, "id;name\r\n1;Åse\r\n", Encoding.Unicode);
            read = await ApiDataRunFile.ReadAsync(csv);
            Assert.Equal((ApiDataRunFormat.Csv, "Åse"), (read.Format, read.Rows[0].Values[1]));

            var big = Path.Combine(folder, "big.csv");
            await using (var stream = File.Create(big)) stream.SetLength(ApiDataRunFile.MaxBytes + 1);
            var refused = await Assert.ThrowsAsync<ApiDataRunFileException>(() => ApiDataRunFile.ReadAsync(big));
            Assert.Contains("at most 10 MB", refused.Message, StringComparison.Ordinal);
            await Assert.ThrowsAsync<FileNotFoundException>(() => ApiDataRunFile.ReadAsync(Path.Combine(folder, "gone.csv")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ColumnsThatLookSecretAreHiddenInReports()
    {
        Assert.True(ApiDataRunFile.LooksSecret("password"));
        Assert.True(ApiDataRunFile.LooksSecret("ClientSecret"));
        Assert.True(ApiDataRunFile.LooksSecret("accessToken"));
        Assert.True(ApiDataRunFile.LooksSecret("API_KEY"));
        Assert.False(ApiDataRunFile.LooksSecret("email"));
        var value = TestSecrets.Make("password");
        var file = Csv("email,password\nann@example.com," + value + "\n");
        Assert.Equal("ann@example.com", file.ReportValue(file.Rows[0], 0));
        Assert.Equal(ApiDataRunFile.HiddenValue, file.ReportValue(file.Rows[0], 1));
    }
}
