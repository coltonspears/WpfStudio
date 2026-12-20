using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Text;

namespace WpfStudio.App.ViewModels;

/// <summary>Turns a stack trace copied from a log or a bug report into places in the open solution.</summary>
public sealed partial class ShellViewModel
{
    // A deep recursion repeats the same few methods, and each one is looked up once.
    private const int StackSymbolLookups = 60;

    [RelayCommand]
    private Task OpenStackTraceAsync() => GuardAsync(async () =>
    {
        if (_clipboard.TryGetText() is not { Length: > 0 } text)
        {
            Status = "Copy a stack trace first, then open it from here";
            return;
        }
        var frames = StackTraceText.Parse(text);
        if (frames.Count == 0)
        {
            Status = "The clipboard holds no .NET stack trace";
            return;
        }
        var workspace = Workspace;
        var found = new List<NavigationResult>();
        var methods = new Dictionary<(string, string), NavigationResult?>();
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            var place = InWorkspace(frame);
            if (place is null && !methods.TryGetValue((frame.Type, frame.Method), out place) && methods.Count < StackSymbolLookups)
                methods[(frame.Type, frame.Method)] = place = await DeclarationAsync(frame);
            if (_disposed || !ReferenceEquals(workspace, Workspace)) return;
            // Rows are grouped by file, so each says which call it is.
            if (place is not null) found.Add(place with { Text = $"#{i + 1}  {frame.Type}.{frame.Method}" });
        }
        var headline = StackTraceText.Headline(text) is { } exception ? exception + " · " : "";
        int elsewhere = frames.Count - found.Count;
        if (found.Count == 0)
        {
            Status = $"None of the trace's {Count(frames.Count, "call", "calls")} is in this solution";
            return;
        }
        ShowResults(headline + Count(found.Count, "call", "calls") + " in this solution" + (elsewhere > 0 ? $" ({elsewhere} elsewhere)" : "") + ",", found);
        await NavigateAsync(found[0].Path, found[0].Line, found[0].Column);
    });

    /// <summary>The line a frame names, in the file it names or, for a trace from another computer, in the workspace file whose path ends the same.</summary>
    private NavigationResult? InWorkspace(StackFrameText frame)
    {
        if (frame.Path is not { } path || frame.Line < 1) return null;
        if (_allFiles.FirstOrDefault(file => file.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } same) return new(same, frame.Line, 1, "");
        var parts = path.Split('/', '\\');
        var candidates = _allFiles.Where(file => Path.GetFileName(file).Equals(parts[^1], StringComparison.OrdinalIgnoreCase))
            .Select(file => (file, shared: file.Split('/', '\\').Reverse().Zip(parts.Reverse()).TakeWhile(pair => pair.First.Equals(pair.Second, StringComparison.OrdinalIgnoreCase)).Count()))
            .OrderByDescending(item => item.shared).Take(2).ToArray();
        // Two files that fit equally well are a guess, and the method's name can still tell them apart.
        return candidates.Length == 0 || candidates.Length == 2 && candidates[0].shared == candidates[1].shared ? null : new(candidates[0].file, frame.Line, 1, "");
    }

    private async Task<NavigationResult?> DeclarationAsync(StackFrameText frame)
    {
        if (!_workspace.IsConnected || frame.Type.Length == 0) return null;
        var type = frame.Type[(frame.Type.LastIndexOf('.') + 1)..];
        // A constructor has no name of its own to search for, so its type stands in for it.
        bool isConstructor = frame.Method == type;
        var symbols = await _workspace.SearchSymbolsAsync(new(isConstructor ? type : type + "." + frame.Method, 50), _lifetime.Token);
        // Only the method of that very type: one with the same name elsewhere would send the reader to the wrong place.
        var match = symbols.FirstOrDefault(symbol =>
        {
            var container = WithoutTypeParameters(symbol.Container ?? "");
            return isConstructor ? (container.Length == 0 ? symbol.Name : container + "." + symbol.Name) == frame.Type : container == frame.Type && symbol.Name == frame.Method;
        });
        return match is null ? null : new(match.Location.Path, match.Location.Line, match.Location.Column, "");
    }

    private static string WithoutTypeParameters(string type)
    {
        var plain = new System.Text.StringBuilder();
        int depth = 0;
        foreach (char c in type)
        {
            if (c == '<') depth++; else if (c == '>') depth--; else if (depth == 0) plain.Append(c);
        }
        return plain.ToString();
    }
}
