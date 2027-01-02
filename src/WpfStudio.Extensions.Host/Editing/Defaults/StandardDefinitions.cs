using System.ComponentModel.Composition;
using System.ComponentModel.Composition.Hosting;
using System.ComponentModel.Composition.Primitives;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Defaults;

/// <summary>
/// Adds the definitions that extensions refer to by name.
/// </summary>
internal static class StandardDefinitions
{
    private static readonly string[] s_layers =
    [
        PredefinedAdornmentLayers.DifferenceSpace,
        PredefinedAdornmentLayers.DifferenceChanges,
        PredefinedAdornmentLayers.DifferenceWordChanges,
        PredefinedAdornmentLayers.CurrentLineHighlighter,
        PredefinedAdornmentLayers.Outlining,
        PredefinedAdornmentLayers.BlockStructure,
        PredefinedAdornmentLayers.TextMarker,
        PredefinedAdornmentLayers.Selection,
        PredefinedAdornmentLayers.Squiggle,
        PredefinedAdornmentLayers.Text,
        PredefinedAdornmentLayers.InterLine,
        PredefinedAdornmentLayers.BraceCompletion,
        PredefinedAdornmentLayers.Caret,
    ];

    private static readonly string[] s_popups =
    [
        IntellisenseSpaceReservationManagerNames.CompletionSpaceReservationManagerName,
        IntellisenseSpaceReservationManagerNames.SignatureHelpSpaceReservationManagerName,
        IntellisenseSpaceReservationManagerNames.QuickInfoSpaceReservationManagerName,
    ];

    private static readonly string[] s_errors =
    [
        PredefinedErrorTypeNames.SyntaxError,
        PredefinedErrorTypeNames.CompilerError,
        PredefinedErrorTypeNames.OtherError,
        PredefinedErrorTypeNames.Warning,
        PredefinedErrorTypeNames.Suggestion,
        PredefinedErrorTypeNames.HintedSuggestion,
    ];

    /// <summary>
    /// Adds them all.
    /// </summary>
    /// <param name="batch">Takes them.</param>
    public static void AddStandardDefinitions(this CompositionBatch batch)
    {
        foreach (var kind in StandardClassifications.All)
        {
            batch.Add(() => new ClassificationTypeDefinition(), kind.Name, "BaseDefinition", kind.Base);
        }

        foreach (var (index, layer) in s_layers.Index())
        {
            batch.Add(() => new AdornmentLayerDefinition(), layer, "After", [.. s_layers[..index].TakeLast(1)]);
        }

        foreach (var (index, popup) in s_popups.Index())
        {
            batch.Add(() => new SpaceReservationManagerDefinition(), popup, "After", [.. s_popups[..index].TakeLast(1)]);
        }

        foreach (var error in s_errors)
        {
            batch.Add(() => new ErrorTypeDefinition(), error, "After");
        }

        foreach (var option in PlainOptions.All)
        {
            batch.Add(() => option, option.Name, "After");
        }
    }

    private static void Add<T>(this CompositionBatch batch, Func<T> make, string name, string relation, params string[] others)
        where T : class
    {
        var metadata = new Dictionary<string, object?>
        {
            [CompositionConstants.ExportTypeIdentityMetadataName] = AttributedModelServices.GetTypeIdentity(typeof(T)),
            ["Name"] = name,
            [relation] = others,
        };
        batch.AddExport(new Export(AttributedModelServices.GetContractName(typeof(T)), metadata, make));
    }
}
