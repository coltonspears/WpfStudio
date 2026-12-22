using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace;

public sealed partial class WorkspaceEngine
{
    private const int CachedBindingOccurrenceCharacters = 16_000_000;
    private readonly ConditionalWeakTable<Compilation, BindingOccurrences> _bindingOccurrences = new();

    /// <summary>The binding references last read for each XAML file of a compilation, with the text and resources they were read from.</summary>
    private sealed class BindingOccurrences
    {
        public readonly Dictionary<string, (string Text, string Resources, XamlSymbolOccurrenceResult Result)> Files = new(StringComparer.OrdinalIgnoreCase);
        public long Characters;
    }

    /// <summary>
    /// The symbols a XAML file of the symbol snapshot refers to, as <see cref="ReadSymbolOccurrences"/> reads them. Every Find References,
    /// rename and CodeLens count reads every XAML file of the solution, and walking each file's binding paths took most of that time
    /// (about 280 ms and 256 MB for 512 views). What a file's bindings refer to depends only on its text, its project's compilation and
    /// the resource files that project can reach, so it is kept for as long as the compilation lives, and read again when the text or
    /// any of those resources differ. Event handlers are kept the same way by <see cref="XamlEventService"/>.
    /// </summary>
    private XamlSymbolOccurrenceResult ReadSnapshotOccurrences(Project project, string path, string text, Compilation compilation,
        ResourceSnapshot resources, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string stamp = resources.OccurrenceStamp(project);
        var cache = _bindingOccurrences.GetValue(compilation, _ => new BindingOccurrences());
        XamlSymbolOccurrenceResult? bindings = null;
        lock (cache)
            if (cache.Files.TryGetValue(path, out var known) && known.Resources == stamp && string.Equals(known.Text, text, StringComparison.Ordinal))
                bindings = known.Result;
        if (bindings is null)
        {
            bindings = _xamlLanguage.GetSymbolOccurrences(text, compilation, token, resources.Context(project, path));
            lock (cache)
            {
                // One entry per file: a new text or new resources replace what the file had.
                if (cache.Files.Remove(path, out var replaced)) cache.Characters -= replaced.Text.Length;
                if (cache.Characters + text.Length > CachedBindingOccurrenceCharacters)
                {
                    cache.Files.Clear();
                    cache.Characters = 0;
                }
                if (text.Length <= CachedBindingOccurrenceCharacters)
                {
                    cache.Files[path] = (text, stamp, bindings);
                    cache.Characters += text.Length;
                }
            }
        }
        return CombineOccurrences(bindings, _xamlEvents.GetSymbolOccurrences(text, compilation, token));
    }
}
