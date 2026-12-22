using System.Text.Json;
using System.Text.Json.Nodes;
using WpfStudio.Api.CodeGeneration;
using WpfStudio.Core.Text.PasteAs;

namespace WpfStudio.App.Features.ClipboardHistory;

/// <summary>
/// Edit › Paste as › JSON as C# classes: the JSON sample on the clipboard through the same generator as Tools › Generate
/// C# models, with its defaults except that no namespace is written and the root type is called Root. The types keep their
/// System.Text.Json attributes, so property names that differ from the JSON still bind; the usings they need are returned
/// so they can be added at the top of the file.
/// </summary>
internal static class PasteAsJsonClasses
{
    /// <summary>The name of the outermost type.</summary>
    public const string RootName = "Root";
    private const string NoObjects = "The JSON on the clipboard has no objects to generate classes for. Copy a JSON object or an array of objects.";

    public static (string? Code, IReadOnlyList<string> Usings, string? Refusal) Generate(string json)
    {
        if (json.Trim().Length == 0) return (null, [], "The clipboard holds no JSON. Copy a JSON sample, such as a response body, and try again.");
        JsonNode? sample;
        try
        {
            sample = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException exception)
        {
            return (null, [], "The clipboard does not hold JSON: " + exception.Message);
        }
        if (sample is not (JsonObject or JsonArray)) return (null, [], NoObjects);
        var options = new CSharpGeneratorOptions { Namespace = "", Features = OutputFeatures.AttributesOnly, TopLevelName = RootName };
        GeneratedCode generated;
        try
        {
            generated = CSharpCodeGenerator.Generate(JsonSampleInferrer.Infer([sample], options), options);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return (null, [], "The JSON on the clipboard could not be read: " + exception.Message);
        }
        var (code, usings) = PasteAsGeneratedCode.SplitHeader(generated.Preview);
        if (code.Length == 0 || generated.Warnings.Any(warning => warning.StartsWith("There are no objects", StringComparison.Ordinal)))
            return (null, [], NoObjects);
        return (code, usings, null);
    }
}
