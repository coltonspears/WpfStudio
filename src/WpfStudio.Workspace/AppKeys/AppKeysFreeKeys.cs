using System.Globalization;
using static WpfStudio.Workspace.AppKeys.AppKeysGestureText;
using Markup = WpfStudio.Workspace.Xaml.XamlAccessibility;

namespace WpfStudio.Workspace.AppKeys;

/// <summary>What a key of the grid is with the chosen modifiers.</summary>
public enum AppKeysKeyUse
{
    Free,
    /// <summary>A binding or a command's gesture uses it.</summary>
    Taken,
    /// <summary>With Alt alone: an access key in the scope.</summary>
    AccessKey,
    /// <summary>A menu shows it as its gesture, but nothing binds it.</summary>
    MenuTextOnly,
    /// <summary>A TextBox, RichTextBox, ListBox or ComboBox in the scope handles it while it has focus.</summary>
    HandledByControl,
    /// <summary>Windows or WPF uses it: Alt+F4, F10, Shift+F10.</summary>
    Reserved,
    /// <summary>WPF refuses it: a letter or digit without Ctrl, Alt or Windows.</summary>
    NotAllowed,
}

/// <summary>One key of the free-shortcut grid.</summary>
public sealed record AppKeysKeyState(string Label, AppKeysGesture Gesture, AppKeysKeyUse Use, string Tip)
{
    public bool IsFree => Use == AppKeysKeyUse.Free;
}

/// <summary>
/// Finds free shortcuts: for chosen modifiers, which of A–Z, 0–9 and F1–F12 the app's bindings, command gestures, access keys,
/// menus and controls leave alone in a scope. A scope is one window or view, with the views it shows, the windows that show it
/// and class bindings; or a whole project.
/// </summary>
public static class AppKeysFreeKeys
{
    /// <summary>A–Z, 0–9 and F1–F12, in that order.</summary>
    public static IReadOnlyList<int> GridKeys { get; } =
        [.. Enumerable.Range(A, 26), .. Enumerable.Range(D0, 10), .. Enumerable.Range(F1, 12)];

    private const int MostNamed = 4;

    /// <summary>The grid of one root, by its key, with the roots whose keys also work in it; or of one project, by its project file; or of every project.</summary>
    public static IReadOnlyList<AppKeysKeyState> Grid(AppKeysMap map, string? project, string? root, AppKeysModifiers modifiers)
    {
        ArgumentNullException.ThrowIfNull(map);
        var roots = map.Roots.Where(item => project is null || item.Project.Equals(project, StringComparison.OrdinalIgnoreCase)).ToList();
        var scope = root is null ? null : roots.FirstOrDefault(item => item.Key == root);
        var keys = scope is null ? null : new HashSet<string>([scope.Key, .. scope.Related], StringComparer.OrdinalIgnoreCase);
        var rows = map.RowsOf(project, null).Where(row => keys is null || keys.Contains(row.RootKey)).ToList();
        // A window with a TextBox and no keys of its own still has the TextBox take Ctrl+C there, so the project's grid counts it.
        var quiet = map.RootsWithoutKeys.Where(item => project is null || item.Project.Equals(project, StringComparison.OrdinalIgnoreCase));
        var controls = (scope is null ? roots.Concat(quiet).SelectMany(item => item.Controls) : scope.Controls).Distinct().ToList();
        var where = scope?.Name ?? map.Projects.FirstOrDefault(item => item.Path.Equals(project, StringComparison.OrdinalIgnoreCase))?.Name ?? "the solution's WPF projects";
        return [.. GridKeys.Select(key => State(new(key, modifiers), rows, controls, where))];
    }

    private static AppKeysKeyState State(AppKeysGesture gesture, List<AppKeysBinding> rows, List<AppKeysControl> controls, string where)
    {
        var label = KeyDisplay(gesture.Key);
        var display = gesture.Display;
        if (!IsValid(gesture.Key, gesture.Modifiers))
            return new(label, gesture, AppKeysKeyUse.NotAllowed, $"{display}: WPF refuses a letter or digit without Ctrl, Alt or Windows.");
        var taken = rows.Where(row => row.Kind is AppKeysKind.KeyBinding or AppKeysKind.CommandGesture or AppKeysKind.BuiltIn && row.Gesture == gesture).ToList();
        if (taken.Count > 0) return new(label, gesture, AppKeysKeyUse.Taken, Named(display, "taken by", taken));
        var access = rows.Where(row => row.Kind == AppKeysKind.AccessKey && row.Gesture == gesture).ToList();
        if (access.Count > 0) return new(label, gesture, AppKeysKeyUse.AccessKey, Named(display, "the access key of", access));
        var menus = rows.Where(row => row.Kind == AppKeysKind.MenuText && row.Gesture == gesture).ToList();
        if (menus.Count > 0) return new(label, gesture, AppKeysKeyUse.MenuTextOnly, Named(display, "shown by a menu but bound to nothing:", menus));
        foreach (var control in controls)
            if (AppKeysBuiltIns.Handles(control.Kind, gesture, control.Editable) is { } does)
                return new(label, gesture, AppKeysKeyUse.HandledByControl, $"{display}: a {Markup.Words(control.Kind)} in {where} handles it while it has focus ({does}).");
        if (Reserved(gesture) is { } reserved) return new(label, gesture, AppKeysKeyUse.Reserved, $"{display}: {reserved}.");
        return new(label, gesture, AppKeysKeyUse.Free, $"{display} is free in {where}. Copy it to get a KeyBinding for it.");
    }

    private static string Named(string display, string what, List<AppKeysBinding> rows)
    {
        var named = rows.Take(MostNamed).Select(row => $"{row.Command} ({System.IO.Path.GetFileName(row.Path)}:{row.Line.ToString(CultureInfo.InvariantCulture)})");
        var more = rows.Count > MostNamed ? $" and {(rows.Count - MostNamed).ToString(CultureInfo.InvariantCulture)} more" : "";
        return $"{display}: {what} {string.Join("; ", named)}{more}.";
    }

    /// <summary>What Windows or WPF does with a gesture before any binding of the app.</summary>
    private static string? Reserved(AppKeysGesture gesture) => (gesture.Key, gesture.Modifiers) switch
    {
        (F1 + 3, AppKeysModifiers.Alt) => "Windows closes the window with it",
        (F1 + 9, AppKeysModifiers.None) => "it moves the focus to the menu bar",
        (F1 + 9, AppKeysModifiers.Shift) => "it opens the context menu",
        _ => null,
    };

    /// <summary>The KeyBinding to paste for a free gesture.</summary>
    public static string KeyBindingXaml(AppKeysGesture gesture)
    {
        ArgumentNullException.ThrowIfNull(gesture);
        return $"<KeyBinding Gesture=\"{gesture.Display}\" Command=\"{{Binding YourCommand}}\" />";
    }
}
