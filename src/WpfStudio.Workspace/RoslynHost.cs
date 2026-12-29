using System.Composition;
using System.Composition.Convention;
using System.Composition.Hosting;
using System.Reflection;
using Microsoft.CodeAnalysis.Host.Mef;

namespace WpfStudio.Workspace;

/// <summary>
/// Roslyn's services for every workspace opened here: the ones MSBuildWorkspace has by default, with the classifiers for regular
/// expressions and JSON in strings among them.
/// </summary>
public static class RoslynHost
{
    /// <summary>Composed once, like Roslyn's own default.</summary>
    public static MefHostServices Services => field ??= Compose(MSBuildMefHostServices.DefaultAssemblies);

    internal static MefHostServices Compose(IEnumerable<Assembly> assemblies) => MefHostServices.Create(
        new ContainerConfiguration().WithAssemblies(assemblies, new EmbeddedLanguageExports()).CreateContainer());

    /// <summary>
    /// These two classifiers are exported with an attribute that inherits its properties. System.Composition takes metadata only
    /// from the properties an attribute declares itself, so Roslyn sees no language they are for and never asks them. Visual
    /// Studio composes with another container, which reads them. Here the same values are given as metadata of their own.
    /// </summary>
    private sealed class EmbeddedLanguageExports : AttributedModelProvider
    {
        private const string ExportName = "ExportEmbeddedLanguageClassifierAttribute";

        public override IEnumerable<Attribute> GetCustomAttributes(Type reflectedType, MemberInfo member)
        {
            // What the container does without a provider: an inherited member's attributes do not count.
            if (member is not Type && member.DeclaringType != reflectedType) return [];
            var attributes = Attribute.GetCustomAttributes(member, inherit: false);
            var export = member is Type ? Array.Find(attributes, attribute => attribute.GetType().Name == ExportName) : null;
            return export is null ? attributes : [.. attributes, .. Metadata(export)];
        }

        public override IEnumerable<Attribute> GetCustomAttributes(Type reflectedType, ParameterInfo parameter) =>
            Attribute.GetCustomAttributes(parameter, inherit: false);

        private static IEnumerable<Attribute> Metadata(Attribute export)
        {
            if (Read(export, "Name") is not (string and ("Regex" or "Json") and var name)) yield break;
            yield return new ExportMetadataAttribute("Name", name);
            yield return new ExportMetadataAttribute("Languages", Read(export, "Languages"));
            yield return new ExportMetadataAttribute("Identifiers", Read(export, "Identifiers"));
            // Also for .NET Framework, where no attribute says that a parameter takes a pattern.
            yield return new ExportMetadataAttribute("SupportsUnannotatedAPIs", true);
        }

        private static object? Read(Attribute export, string property) => export.GetType().GetProperty(property)?.GetValue(export);
    }
}
