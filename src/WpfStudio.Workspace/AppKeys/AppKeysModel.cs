namespace WpfStudio.Workspace.AppKeys;

/// <summary>Where a row of the keyboard map comes from.</summary>
public enum AppKeysKind
{
    /// <summary>A <c>KeyBinding</c> in XAML or code.</summary>
    KeyBinding,
    /// <summary>A <c>MouseBinding</c> in XAML or code.</summary>
    MouseBinding,
    /// <summary>A gesture of a command the app defines, a <c>RoutedUICommand</c> or <c>RoutedCommand</c> built in code.</summary>
    CommandGesture,
    /// <summary>A gesture of a WPF command (<c>ApplicationCommands.Save</c>) that a <c>CommandBinding</c> of the app takes up.</summary>
    BuiltIn,
    /// <summary>A menu item's <c>InputGestureText</c>, which only shows text.</summary>
    MenuText,
    /// <summary>An access key: the letter after <c>_</c> in a header or content, pressed with Alt.</summary>
    AccessKey,
}

/// <summary>A control that handles keys of its own, found in a window or view.</summary>
public sealed record AppKeysControl(string Kind, bool Editable = false)
{
    public string Display => Editable ? $"editable {Kind}" : Kind;
}

/// <summary>One row of the keyboard map: a gesture, what it does, where it is written and where it works.</summary>
public sealed record AppKeysBinding
{
    public required AppKeysKind Kind { get; init; }
    /// <summary>The gesture; null when it is set in code or by a binding, cannot be read, or is an access key no key stands for.</summary>
    public AppKeysGesture? Gesture { get; init; }
    /// <summary>"Ctrl+S", "Alt+F" for an access key, "set in code", or the menu text as written.</summary>
    public required string GestureText { get; init; }
    /// <summary>What it does: the command (a binding path, <c>ApplicationCommands.Save</c>), a handler, or the control it focuses.</summary>
    public required string Command { get; init; }
    /// <summary>The command as compared between rows: "ApplicationCommands.Save", "Binding:SaveCommand"; empty when unknown.</summary>
    public string CommandId { get; init; } = "";
    public required string Path { get; init; }
    public int Line { get; init; }
    public int Column { get; init; }
    public int Start { get; init; }
    public int Length { get; init; }
    /// <summary>"Window/Grid/ListBox#Orders/ListBox.InputBindings/KeyBinding[2]".</summary>
    public string ElementPath { get; init; } = "";
    /// <summary>The window or view it belongs to: a XAML file's path, "code:Namespace.Class" or "class:TextBox".</summary>
    public required string RootKey { get; init; }
    /// <summary>The window or view as people name it: its class, or its root element.</summary>
    public required string Root { get; init; }
    /// <summary>Where it works: the root, the element that owns the InputBindings, the menu level of an access key.</summary>
    public required string Scope { get; init; }
    /// <summary>The project file of the project it is in.</summary>
    public string Project { get; init; } = "";

    // What the analysis needs and the table does not show.
    /// <summary>The InputBindings it is in, numbered within its file; 0 when it is not in one.</summary>
    internal int Owner { get; init; }
    internal bool OwnerIsRoot { get; init; }
    /// <summary>The class whose code adds it, for a binding made in C#.</summary>
    internal string? CodeClass { get; init; }
    /// <summary>The controls inside the element that owns it, in the same file.</summary>
    internal IReadOnlyList<AppKeysControl> Inside { get; init; } = [];
    /// <summary>For a menu item: the menu text read as a gesture, the item's command and its header.</summary>
    internal string Header { get; init; } = "";
}

/// <summary>A problem with the app's keys, with what to do about it.</summary>
public sealed record AppKeysFinding(string Id, string Severity, string Message, string Hint, string Path, int Line, int Column, int Start, int Length)
{
    public string RootKey { get; init; } = "";
    public string Project { get; init; } = "";
    /// <summary>The gesture the finding is about, as the table shows it; empty when it is about none.</summary>
    public string GestureText { get; init; } = "";
}

/// <summary>A window, view or class that has keys of its own.</summary>
public sealed record AppKeysRoot(string Key, string Name, string Kind, string Path, string Project)
{
    /// <summary>The roots whose keys also work in this one: the views it shows and the windows that show it, and class bindings.</summary>
    public IReadOnlyList<string> Related { get; init; } = [];
    /// <summary>The controls with keys of their own in it or in the views it shows.</summary>
    public IReadOnlyList<AppKeysControl> Controls { get; init; } = [];
    /// <summary>A KeyDown or PreviewKeyDown handler in its markup or code, which can act on any key.</summary>
    public bool HandlesKeysInCode { get; init; }
}

public sealed record AppKeysProject(string Name, string Path);

/// <summary>The keys of the solution's WPF projects, with the problems found in them.</summary>
public sealed record AppKeysMap(IReadOnlyList<AppKeysProject> Projects, IReadOnlyList<AppKeysRoot> Roots, IReadOnlyList<AppKeysBinding> Bindings,
    IReadOnlyList<AppKeysFinding> Findings, IReadOnlyList<string> Notes, bool Truncated)
{
    public static AppKeysMap Empty { get; } = new([], [], [], [], [], false);

    /// <summary>
    /// Windows and views with no keys of their own but with controls that handle keys, such as a TextBox. They are not listed with
    /// <see cref="Roots"/>, but their controls still take keys in the free-key grid of the whole project.
    /// </summary>
    public IReadOnlyList<AppKeysRoot> RootsWithoutKeys { get; init; } = [];

    /// <summary>The rows of one project, by its project file, and of one root, by its key; null for all of them.</summary>
    public IEnumerable<AppKeysBinding> RowsOf(string? project, string? root) =>
        Bindings.Where(row => (project is null || row.Project.Equals(project, StringComparison.OrdinalIgnoreCase)) && (root is null || row.RootKey == root));

    public IEnumerable<AppKeysFinding> FindingsOf(string? project, string? root) =>
        Findings.Where(finding => (project is null || finding.Project.Equals(project, StringComparison.OrdinalIgnoreCase)) && (root is null || finding.RootKey == root));

    /// <summary>The findings written at a row's place, so the table can mark the rows that have problems.</summary>
    public IEnumerable<AppKeysFinding> FindingsAt(AppKeysBinding row) =>
        Findings.Where(finding => finding.Start == row.Start && finding.Path.Equals(row.Path, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The rules, by id, as Problems and the map show them.</summary>
public static class AppKeysRules
{
    public const string Refused = "XAMLKEY001";
    public const string Unreadable = "XAMLKEY002";
    public const string BoundTwice = "XAMLKEY003";
    public const string TextOnly = "XAMLKEY004";
    public const string Contradicts = "XAMLKEY005";
    public const string Shadowed = "XAMLKEY007";
    public const string NoMenuAccessKey = "XAMLKEY008";
    public const string TypingKey = "XAMLKEY009";
    /// <summary>The accessibility rule for two equal access keys, which Problems already reports; the map shows it with its id.</summary>
    public const string DuplicateAccessKey = "WSA005";

    public static IReadOnlyList<(string Id, string Title)> All { get; } =
    [
        (Refused, "WPF refuses the gesture"), (Unreadable, "The gesture cannot be read, or names no key"), (BoundTwice, "The same gesture is bound twice"),
        (TextOnly, "The menu shows a gesture nothing binds"), (Contradicts, "The menu shows a gesture other than its command's"),
        (Shadowed, "A control handles the gesture before the binding"), (NoMenuAccessKey, "A top-level menu item has no access key"),
        (TypingKey, "A letter or digit without Ctrl, Alt or Windows"), (DuplicateAccessKey, "Two equal access keys in one menu level or window"),
    ];
}
