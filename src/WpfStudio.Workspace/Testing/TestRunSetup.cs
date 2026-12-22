namespace WpfStudio.Workspace.Testing;

/// <summary>An environment variable a test run sets. Its value can be a secret, such as a connection string, and is never written to a command line or the output.</summary>
public sealed record TestRunSetupVariable(string Name, string Value);

/// <summary>
/// How the tests of a workspace run, whatever started the run: a settings file in place of the project's own, environment variables for the
/// test process, a configuration and a framework in place of the build toolbar's, and arguments of the person's own. Null and empty mean
/// "as it would be without a setup".
/// </summary>
public sealed record TestRunSetup(string? SettingsFile = null, IReadOnlyList<TestRunSetupVariable>? Environment = null, string? Configuration = null, string? Framework = null,
    string? ExtraArguments = null)
{
    public static TestRunSetup None { get; } = new();

    public IReadOnlyList<TestRunSetupVariable> Variables => Environment ?? [];

    /// <summary>True when the setup changes anything about a run.</summary>
    public bool IsActive => !string.IsNullOrWhiteSpace(SettingsFile) || Variables.Count > 0 || !string.IsNullOrWhiteSpace(Configuration) || !string.IsNullOrWhiteSpace(Framework)
        || !string.IsNullOrWhiteSpace(ExtraArguments);

    /// <summary>The extra arguments as the run passes them, split the way launch-profile arguments are.</summary>
    public IReadOnlyList<string> ExtraArgumentList => string.IsNullOrWhiteSpace(ExtraArguments) ? [] : BuildService.SplitArguments(ExtraArguments);

    /// <summary>What the setup changes, in a line for each part, for a tooltip. Names the variables and never says their values.</summary>
    public string Describe()
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(SettingsFile)) lines.Add("Settings file: " + System.IO.Path.GetFileName(SettingsFile));
        if (Variables.Count > 0) lines.Add((Variables.Count == 1 ? "1 environment variable: " : $"{Variables.Count} environment variables: ") + string.Join(", ", Variables.Select(variable => variable.Name)));
        if (!string.IsNullOrWhiteSpace(Configuration)) lines.Add("Configuration: " + Configuration);
        if (!string.IsNullOrWhiteSpace(Framework)) lines.Add("Framework: " + Framework);
        if (!string.IsNullOrWhiteSpace(ExtraArguments)) lines.Add("Extra arguments: " + ExtraArguments.Trim());
        return lines.Count == 0 ? "Tests run as the project and the build toolbar say" : string.Join(System.Environment.NewLine, lines);
    }

    /// <summary>
    /// Why <paramref name="name"/> cannot be the name of a variable, or null when it can: it is empty, holds an equals sign or a line break,
    /// or another row already has it. Windows does not tell upper from lower case in these names, so neither does this.
    /// </summary>
    public static string? CheckName(string name, IEnumerable<string> others)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Type a name";
        if (name.Trim() != name) return "Remove the spaces around the name";
        if (name.Contains('=', StringComparison.Ordinal)) return "A name cannot contain =";
        if (name.Any(char.IsControl)) return "A name cannot contain a line break or a tab";
        if (others.Any(other => string.Equals(other, name, StringComparison.OrdinalIgnoreCase))) return "This name is already set above";
        return null;
    }
}

/// <summary>Writes a test run's command for people to read: in the Output pane before it starts, and below the run setup's arguments.</summary>
public static class TestRunSetupCommand
{
    /// <summary>
    /// The command line of <paramref name="start"/>, and the names of the setup's environment variables on a line of their own. Their values
    /// are never written, wherever they would be.
    /// </summary>
    public static string Describe(System.Diagnostics.ProcessStartInfo start, TestRunSetup? setup)
    {
        var program = System.IO.Path.GetFileNameWithoutExtension(start.FileName);
        var line = "> " + Render(program, start.ArgumentList);
        var variables = setup?.Variables ?? [];
        if (variables.Count > 0) line += System.Environment.NewLine + "  Environment: " + string.Join(", ", variables.Select(variable => variable.Name)) + " (values not shown)";
        return Conceal(line, variables);
    }

    /// <summary>
    /// The <c>dotnet test</c> command a run of <paramref name="projectPath"/> would start with this setup, for the run setup form to show
    /// below its arguments. The variables' values are not in it.
    /// </summary>
    public static string Preview(TestRunSetup setup, string configuration, string projectPath) =>
        Conceal(Render("dotnet", BuildService.CreateTestArguments(new(projectPath, configuration, Setup: setup), "<results>")), setup.Variables);

    /// <summary>A program and its arguments as a Windows command line, with quotes only where an argument needs them.</summary>
    public static string Render(string program, IEnumerable<string> arguments) => string.Join(' ', new[] { program }.Concat(arguments.Select(Quote)));

    /// <summary>The text with every value of <paramref name="variables"/> replaced, for a value someone also typed into the extra arguments.</summary>
    /// <param name="shortest">Shorter values are left, so that a value such as <c>on</c> does not hide every such word.</param>
    public static string Conceal(string text, IEnumerable<TestRunSetupVariable> variables, int shortest = 3)
    {
        // The longest first, so that a value inside another is not left half shown.
        foreach (var value in variables.Select(variable => variable.Value).Where(value => value.Length >= shortest).Distinct(StringComparer.Ordinal).OrderByDescending(value => value.Length))
            text = text.Replace(value, "•••", StringComparison.Ordinal);
        return text;
    }

    private static string Quote(string argument)
    {
        if (argument.Length > 0 && !argument.Any(c => char.IsWhiteSpace(c) || c == '"')) return argument;
        var quoted = new System.Text.StringBuilder("\"");
        int backslashes = 0;
        foreach (char c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            // Backslashes before a quote are doubled, and the quote is escaped, as CommandLineToArgvW reads them.
            quoted.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes).Append(c);
            backslashes = 0;
        }
        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }
}
