using System.ComponentModel.Composition.Primitives;

namespace WpfStudio.Extensions.Host.Composition;

/// <summary>
/// Finds the parts that are left out of the composition, which otherwise happens without a word.
/// </summary>
internal static class PartFaults
{
    /// <summary>
    /// Finds them. A part that only lacks another part that is left out isn't mentioned, because it isn't at fault itself.
    /// </summary>
    /// <param name="parts">All parts.</param>
    /// <param name="given">What is there without a part.</param>
    public static IReadOnlyList<PartFault> Find(IEnumerable<ComposablePartDefinition> parts, IEnumerable<ExportDefinition> given)
    {
        var fixedExports = given.ToLookup(export => export.ContractName);
        var all = parts.ToList();
        var exports = all.SelectMany(part => part.ExportDefinitions).ToLookup(export => export.ContractName);
        var faults = new List<PartFault>();
        foreach (var part in all)
        {
            foreach (var import in part.ImportDefinitions.Where(import => import.Cardinality == ImportCardinality.ExactlyOne || import.Cardinality == ImportCardinality.ZeroOrOne))
            {
                var found = exports[import.ContractName].Concat(fixedExports[import.ContractName]).Count(import.IsConstraintSatisfiedBy);
                if (found > 1 || (found == 0 && import.Cardinality == ImportCardinality.ExactlyOne))
                {
                    faults.Add(new PartFault(part.ToString() ?? "", import.ContractName, found));
                }
            }
        }

        return faults;
    }
}
