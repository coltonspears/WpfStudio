namespace WpfStudio.Core.Scratchpad;

/// <summary>
/// The program a new scratchpad starts with. Everything it relies on is in the file, where it can be read and changed:
/// the <c>Dump</c> helper, the UTF-8 output line and the property that lets Dump use reflection-based JSON.
/// </summary>
public static class ScratchpadTemplate
{
    /// <summary>The starting program; <paramref name="name"/> is the scratchpad's name without ".cs".</summary>
    public static string StartingProgram(string name) => Program(name, name.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal));

    private static string Program(string name, string interpolated) =>
        $$"""
        // {{name}}: run it with Ctrl+Alt+F5; the output appears in the Output pane.
        // Directives go at the top, above the code, for example:
        //   #:package Humanizer.Core@2.14.1
        //   #:project ../MyApp/MyApp.csproj
        // Console.ReadLine is not supported: the program's input is closed.
        // Dump uses reflection-based JSON, which native AOT (the default for file-based programs) turns off.
        #:property PublishAot=false

        // The Output pane reads the program's output as UTF-8.
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var numbers = Enumerable.Range(1, 5).ToArray();
        Console.WriteLine($"Hello from {{interpolated}}: the sum is {numbers.Sum()}");
        Dump(numbers.Select(n => new { Number = n, Square = n * n }), "Squares");

        // Prints a value as indented JSON, or with ToString() when it cannot be written as JSON.
        static void Dump(object? value, string? label = null)
        {
            if (label is not null) Console.WriteLine(label + ":");
            string text;
            if (value is null or string) text = value as string ?? "null";
            else
            {
                try
                {
                    text = System.Text.Json.JsonSerializer.Serialize(value, DumpJson.Options);
                    if (text == "{}") text = value.ToString() ?? "";
                }
                catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
                {
                    text = value.ToString() ?? "";
                }
            }
            Console.WriteLine(text);
        }

        static class DumpJson
        {
            public static readonly System.Text.Json.JsonSerializerOptions Options = new()
            {
                WriteIndented = true,
                IncludeFields = true,
                ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            };
        }

        """.ReplaceLineEndings();
}
