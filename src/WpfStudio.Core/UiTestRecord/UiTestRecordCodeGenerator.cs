using System.Globalization;
using System.Text;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Core.UiTestRecord;

/// <summary>What to call a generated test, where it finds the app, and what it is written with.</summary>
/// <param name="AppPath">The program the test starts, written as a setting at the top of the class.</param>
/// <param name="AppName">The app's project, for the file's first comment.</param>
/// <param name="MaximumCharacters">When above 0, steps are left out from the end until the text fits, and the result says so.</param>
public sealed record UiTestRecordCodeOptions(string Namespace, string ClassName, string MethodName, string AppPath,
    UiTestRecordDriver Driver = UiTestRecordDriver.FlaUI, UiTestRecordTestFramework Framework = UiTestRecordTestFramework.XUnit,
    string? AppName = null, int MaximumCharacters = 0);

/// <summary>A generated test file. <paramref name="Notes"/> lists steps that could not be written as code, and steps left out to fit.</summary>
public sealed record UiTestRecordGeneratedCode(string Text, int StepsIncluded, int StepsTotal, IReadOnlyList<string> Notes)
{
    public bool IsCut => StepsIncluded < StepsTotal;
}

/// <summary>
/// Writes a recording as a C# test class that starts the app, replays each step through UI Automation, and asserts each check. Every
/// step is a commented line or two; waiting is done by polling with a deadline, never by sleeping a fixed time. Pure: it reads and
/// writes no files.
/// </summary>
public static class UiTestRecordCodeGenerator
{
    /// <summary>The UI Automation control types that both FlaUI and System.Windows.Automation name the same way.</summary>
    public static IReadOnlySet<string> ControlTypes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "Button", "Calendar", "CheckBox", "ComboBox", "Custom", "DataGrid", "DataItem", "Document", "Edit", "Group", "Header", "HeaderItem",
        "Hyperlink", "Image", "List", "ListItem", "Menu", "MenuBar", "MenuItem", "Pane", "ProgressBar", "RadioButton", "ScrollBar",
        "Separator", "Slider", "Spinner", "SplitButton", "StatusBar", "Tab", "TabItem", "Table", "Text", "Thumb", "TitleBar", "ToolBar",
        "ToolTip", "Tree", "TreeItem", "Window",
    };

    // Key names as the recorder writes them, with FlaUI's VirtualKeyShort member and the Windows virtual-key code.
    private static readonly Dictionary<string, (string FlaUI, int Code)> Keys = BuildKeys();

    private static Dictionary<string, (string, int)> BuildKeys()
    {
        var keys = new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ctrl"] = ("CONTROL", 0x11), ["Alt"] = ("ALT", 0x12), ["Shift"] = ("SHIFT", 0x10),
            ["Enter"] = ("RETURN", 0x0D), ["Escape"] = ("ESCAPE", 0x1B), ["Tab"] = ("TAB", 0x09), ["Delete"] = ("DELETE", 0x2E),
            ["Backspace"] = ("BACK", 0x08), ["Space"] = ("SPACE", 0x20), ["Home"] = ("HOME", 0x24), ["End"] = ("END", 0x23),
            ["PageUp"] = ("PRIOR", 0x21), ["PageDown"] = ("NEXT", 0x22), ["Left"] = ("LEFT", 0x25), ["Up"] = ("UP", 0x26),
            ["Right"] = ("RIGHT", 0x27), ["Down"] = ("DOWN", 0x28), ["Insert"] = ("INSERT", 0x2D), ["Plus"] = ("OEM_PLUS", 0xBB),
            ["Minus"] = ("OEM_MINUS", 0xBD), ["Comma"] = ("OEM_COMMA", 0xBC), ["Period"] = ("OEM_PERIOD", 0xBE),
        };
        for (char c = 'A'; c <= 'Z'; c++) keys[c.ToString()] = ("KEY_" + c, c);
        for (char c = '0'; c <= '9'; c++) keys[c.ToString()] = ("KEY_" + c, c);
        for (int i = 1; i <= 24; i++) keys["F" + i.ToString(CultureInfo.InvariantCulture)] = ("F" + i.ToString(CultureInfo.InvariantCulture), 0x6F + i);
        return keys;
    }

    /// <summary>The keys of a gesture such as Ctrl+Shift+S, as FlaUI names them and as virtual-key codes; null when one is not known.</summary>
    public static IReadOnlyList<(string FlaUI, int Code)>? ParseGesture(string? gesture)
    {
        if (string.IsNullOrWhiteSpace(gesture)) return null;
        var keys = new List<(string, int)>();
        foreach (string part in gesture.Split('+'))
        {
            if (!Keys.TryGetValue(part.Trim(), out var key)) return null;
            keys.Add(key);
        }
        return keys;
    }

    /// <summary>
    /// The test for <paramref name="steps"/>. With a <see cref="UiTestRecordCodeOptions.MaximumCharacters"/> budget, steps are left out from
    /// the end until it fits; a budget too small for the class without any step is refused with an <see cref="ArgumentException"/>.
    /// </summary>
    public static UiTestRecordGeneratedCode Generate(IReadOnlyList<UiTestRecordStep> steps, UiTestRecordCodeOptions options)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(options);
        if (UiTestRecordNames.NamesProblem(options.ClassName, options.MethodName) is { } problem) throw new ArgumentException(problem, nameof(options));
        var full = Write(steps, steps.Count, options);
        if (options.MaximumCharacters <= 0 || full.Text.Length <= options.MaximumCharacters) return full;
        // The most steps that fit: the text only grows with the steps it holds.
        int low = 0, high = steps.Count - 1;
        var best = Write(steps, 0, options);
        if (best.Text.Length > options.MaximumCharacters)
        {
            string needed = best.Text.Length.ToString("N0", CultureInfo.InvariantCulture);
            throw new ArgumentException($"{options.MaximumCharacters.ToString("N0", CultureInfo.InvariantCulture)} characters cannot hold the test: its class alone, without any step, takes {needed}. Ask for at least {needed}.");
        }
        while (low <= high)
        {
            int middle = (low + high) / 2;
            var candidate = Write(steps, middle, options);
            if (candidate.Text.Length <= options.MaximumCharacters)
            {
                best = candidate;
                low = middle + 1;
            }
            else high = middle - 1;
        }
        return best;
    }

    private static UiTestRecordGeneratedCode Write(IReadOnlyList<UiTestRecordStep> steps, int count, UiTestRecordCodeOptions options)
    {
        var writer = new Writer(options);
        var notes = new List<string>();
        var body = new StringBuilder();
        UiTestRecordWindow? current = steps.Take(count).FirstOrDefault(step => step.Window is not null && step.Kind != UiTestRecordKinds.WindowClosed)?.Window;
        body.AppendLine($"            var window = await WindowAsync({Literal(current?.Title)}, {Literal(current?.AutomationId)});");
        writer.Use("WindowAsync");
        for (int i = 0; i < count; i++)
        {
            var step = steps[i];
            int number = i + 1;
            body.AppendLine();
            if (step.Kind == UiTestRecordKinds.WindowOpened)
            {
                body.AppendLine($"            // {number}. {Comment(UiTestRecordDescriptions.Describe(step))}: the next steps happen in it.");
                body.AppendLine($"            window = await WindowAsync({Literal(step.Window?.Title)}, {Literal(step.Window?.AutomationId)});");
                current = step.Window;
                continue;
            }
            if (step.Kind == UiTestRecordKinds.WindowClosed)
            {
                body.AppendLine($"            // {number}. {Comment(UiTestRecordDescriptions.Describe(step))}.");
                body.AppendLine($"            await GoneAsync({Literal(step.Window?.Title)}, {Literal(step.Window?.AutomationId)});");
                writer.Use("GoneAsync");
                if (SameWindow(step.Window, current)) current = null;
                continue;
            }
            if (step.Window is not null && !SameWindow(step.Window, current))
            {
                body.AppendLine($"            // The next steps happen in window {Comment(UiTestRecordDescriptions.WindowLabel(step.Window))}.");
                body.AppendLine($"            window = await WindowAsync({Literal(step.Window.Title)}, {Literal(step.Window.AutomationId)});");
                body.AppendLine();
                current = step.Window;
            }
            WriteStep(writer, body, step, number, notes);
        }
        if (count < steps.Count)
        {
            string cut = count + 1 == steps.Count
                ? $"Step {steps.Count} was left out to keep the text short."
                : $"Steps {count + 1} to {steps.Count} were left out to keep the text short.";
            body.AppendLine();
            body.AppendLine($"            // {cut}");
            notes.Add(cut);
        }
        return new(writer.File(body.ToString()), count, steps.Count, notes);
    }

    private static void WriteStep(Writer writer, StringBuilder body, UiTestRecordStep step, int number, List<string> notes)
    {
        string description = UiTestRecordDescriptions.Describe(step);
        string what = UiTestRecordDescriptions.Target(step.Target, step.ElementType);
        body.AppendLine(step.Target.Kind == UiTestRecordLocatorKinds.None
            ? $"            // {number}. {Comment(description)}."
            : $"            // {number}. {Comment(description)}, found by {Comment(UiTestRecordDescriptions.Locator(step.Target with { Note = null }))}.");
        if (step.Target.Strength == UiTestRecordStrengths.Weak && step.Target.Note is { Length: > 0 } weak)
            body.AppendLine($"            // Weak: {Comment(weak)}");
        if (step.Source is { } source)
            body.AppendLine($"            // Written in {Comment(SourceFile(source.Uri))}, line {source.Line.ToString(CultureInfo.InvariantCulture)}.");
        string? find = writer.FindAsync(step.Target, what);
        if (step.Kind == UiTestRecordKinds.Key)
        {
            var keys = ParseGesture(step.Value);
            if (keys is null)
            {
                Skip(body, notes, number, $"the test cannot press {step.Value ?? "an unnamed key"}.");
                return;
            }
            if (find is not null)
            {
                body.AppendLine($"            FocusElement({find});");
                writer.Use("FocusElement");
            }
            body.AppendLine($"            Press({writer.Keys(keys)});");
            writer.Use("Press");
            return;
        }
        if (find is null)
        {
            Skip(body, notes, number, "nothing identifies its element. Give the element an AutomationId and record the step again.");
            return;
        }
        switch (step.Kind)
        {
            case UiTestRecordKinds.Click:
                body.AppendLine($"            ClickElement({find});");
                writer.Use("ClickElement");
                break;
            case UiTestRecordKinds.Type:
                body.AppendLine($"            SetText({find}, {Literal(step.Value ?? "")});");
                writer.Use("SetText");
                break;
            case UiTestRecordKinds.Secret:
                string variable = UiTestRecordNames.VariableProblem(step.Variable) is null ? step.Variable! : UiTestRecordNames.ProposeVariable(step.Target.Value);
                body.AppendLine($"            SetText({find}, Secret({Literal(variable)}));");
                writer.Use("SetText");
                writer.Use("Secret");
                break;
            case UiTestRecordKinds.Select:
                string item = step.ItemByText && step.Value is { Length: > 0 } text ? Literal(text) : "null";
                body.AppendLine($"            await SelectItemAsync({find}, {item}, {(step.Index ?? 0).ToString(CultureInfo.InvariantCulture)});");
                writer.Use("SelectItemAsync");
                break;
            case UiTestRecordKinds.Toggle:
                body.AppendLine($"            SetToggle({find}, {step.Value switch { "true" => "true", "false" => "false", _ => "null" }});");
                writer.Use("SetToggle");
                break;
            case UiTestRecordKinds.Check:
                WriteCheck(writer, body, step, number, find);
                break;
            default:
                Skip(body, notes, number, $"the recorder does not know how to replay a '{step.Kind}' step.");
                break;
        }
    }

    private static void WriteCheck(Writer writer, StringBuilder body, UiTestRecordStep step, int number, string find)
    {
        string element = "element" + number.ToString(CultureInfo.InvariantCulture);
        bool expected = step.Value != "false";
        switch (step.Check)
        {
            case UiTestRecordChecks.TextEquals:
                string text = Literal(step.Value ?? "");
                body.AppendLine($"            var {element} = {find};");
                body.AppendLine("            " + writer.AssertEqual(text, $"await WaitForAsync(() => TextOf({element}), text => text == {text})") + ";");
                writer.Use("TextOf");
                break;
            case UiTestRecordChecks.IsEnabled:
                body.AppendLine($"            var {element} = {find};");
                body.AppendLine("            " + writer.AssertBool(expected, $"await WaitForAsync(() => {writer.IsEnabled(element)}, enabled => {(expected ? "enabled" : "!enabled")})") + ";");
                break;
            case UiTestRecordChecks.IsChecked:
                body.AppendLine($"            var {element} = {find};");
                body.AppendLine("            " + writer.AssertBool(expected, $"await WaitForAsync(() => IsChecked({element}), isChecked => {(expected ? "isChecked" : "!isChecked")})") + ";");
                writer.Use("IsChecked");
                break;
            case UiTestRecordChecks.IsVisible:
                // A hidden WPF element leaves the UI Automation tree, so this looks it up on each try rather than waiting for it first.
                body.AppendLine("            " + writer.AssertBool(expected, $"await WaitForAsync(() => IsVisible({writer.Find(step.Target)}), visible => {(expected ? "visible" : "!visible")})") + ";");
                writer.Use("IsVisible");
                break;
            case UiTestRecordChecks.ItemCount:
                string count = int.TryParse(step.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= 0
                    ? value.ToString(CultureInfo.InvariantCulture) : "0";
                body.AppendLine($"            var {element} = {find};");
                body.AppendLine("            " + writer.AssertEqual(count, $"await WaitForAsync(() => ItemCount({element}), count => count == {count})") + ";");
                writer.Use("ItemCount");
                break;
        }
    }

    private static void Skip(StringBuilder body, List<string> notes, int number, string why)
    {
        body.AppendLine($"            // This step is not replayed: {Comment(why)}");
        notes.Add($"Step {number} is not replayed: {why}");
    }

    private static bool SameWindow(UiTestRecordWindow? a, UiTestRecordWindow? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a.AutomationId is { Length: > 0 } || b.AutomationId is { Length: > 0 }) return a.AutomationId == b.AutomationId;
        return a.Title == b.Title;
    }

    private static string SourceFile(string uri)
    {
        int cut = Math.Max(uri.LastIndexOf('/'), uri.LastIndexOf('\\'));
        return cut >= 0 && cut < uri.Length - 1 ? uri[(cut + 1)..] : uri;
    }

    /// <summary>A C# string literal for <paramref name="text"/>, or null: quotes, backslashes and every character that could end a line are escaped.</summary>
    public static string Literal(string? text)
    {
        if (text is null) return "null";
        var builder = new StringBuilder(text.Length + 2).Append('"');
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\0':
                    builder.Append("\\0");
                    break;
                default:
                    // A lone surrogate cannot be written to a UTF-8 file, so it is escaped; a pair is kept as it is.
                    bool pair = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
                    if (pair) builder.Append(c).Append(text[++i]);
                    else if (char.IsControl(c) || char.IsSurrogate(c) || c is '\u2028' or '\u2029' or '\u0085')
                        builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else builder.Append(c);
                    break;
            }
        }
        return builder.Append('"').ToString();
    }

    /// <summary>Text for a // comment: on one line, without characters C# would read as the end of the line.</summary>
    public static string Comment(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text) builder.Append(char.IsControl(c) || c is '\u2028' or '\u2029' or '\u0085' ? ' ' : c);
        return builder.ToString();
    }

    /// <summary>The parts that differ between FlaUI and System.Windows.Automation, and between test frameworks.</summary>
    private sealed class Writer(UiTestRecordCodeOptions options)
    {
        private readonly HashSet<string> _used = new(StringComparer.Ordinal);
        private bool FlaUI => options.Driver == UiTestRecordDriver.FlaUI;

        public void Use(string helper)
        {
            if (!_used.Add(helper)) return;
            foreach (string dependency in Dependencies(helper)) Use(dependency);
        }

        private IEnumerable<string> Dependencies(string helper) => helper switch
        {
            "WindowAsync" or "GoneAsync" => ["WaitForAsync", "TopLevel", "Describe"],
            "FindAsync" => ["WaitForAsync", "Find"],
            "FindPathAsync" => ["WaitForAsync", "FindPath"],
            "Find" => ["TopLevel"],
            "SelectItemAsync" => ["WaitForAsync", "FocusElement"],
            "ClickElement" => FlaUI ? ["FocusElement"] : ["FocusElement", "ClickAt"],
            "SetToggle" => FlaUI ? ["FocusElement"] : ["FocusElement", "ClickAt"],
            "SetText" => ["FocusElement"],
            "ClickAt" => ["SetCursorPos", "mouse_event"],
            "Press" => FlaUI ? [] : ["keybd_event"],
            _ => [],
        };

        /// <summary>The expression that waits for the element and returns it; null when nothing finds it.</summary>
        public string? FindAsync(UiTestRecordLocator locator, string description)
        {
            if (Condition(locator) is { } condition)
            {
                Use("FindAsync");
                return $"await FindAsync(window, {condition}, {Literal(description)})";
            }
            if (PathParts(locator) is { } parts)
            {
                Use("FindPathAsync");
                return $"await FindPathAsync(window, {Literal(description)}, {parts})";
            }
            return null;
        }

        /// <summary>The expression that looks for the element once and is null when it is not there.</summary>
        public string Find(UiTestRecordLocator locator)
        {
            if (Condition(locator) is { } condition)
            {
                Use("Find");
                return $"Find(window, {condition})";
            }
            if (PathParts(locator) is { } parts)
            {
                Use("FindPath");
                return $"FindPath(window, {parts})";
            }
            return "null";
        }

        private string? Condition(UiTestRecordLocator locator)
        {
            switch (locator.Kind)
            {
                case UiTestRecordLocatorKinds.AutomationId or UiTestRecordLocatorKinds.Name when locator.Value is { Length: > 0 } id:
                    return FlaUI ? $"cf => cf.ByAutomationId({Literal(id)})" : $"new PropertyCondition(AutomationElement.AutomationIdProperty, {Literal(id)})";
                case UiTestRecordLocatorKinds.AutomationName or UiTestRecordLocatorKinds.Text when locator.Value is { Length: > 0 } name:
                    bool typed = locator.ControlType is { } type && ControlTypes.Contains(type);
                    if (FlaUI)
                        return typed ? $"cf => cf.ByName({Literal(name)}).And(cf.ByControlType(ControlType.{locator.ControlType}))" : $"cf => cf.ByName({Literal(name)})";
                    return typed
                        ? $"new AndCondition(new PropertyCondition(AutomationElement.NameProperty, {Literal(name)}), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.{locator.ControlType}))"
                        : $"new PropertyCondition(AutomationElement.NameProperty, {Literal(name)})";
                default:
                    return null;
            }
        }

        private static string? PathParts(UiTestRecordLocator locator)
        {
            if (locator.Kind != UiTestRecordLocatorKinds.Path || locator.Path is not { Count: > 0 } path) return null;
            if (path.Any(part => !ControlTypes.Contains(part.ControlType) || part.Index < 0)) return null;
            return string.Join(", ", path.Select(part => $"(ControlType.{part.ControlType}, {part.Index.ToString(CultureInfo.InvariantCulture)})"));
        }

        public string Keys(IReadOnlyList<(string FlaUI, int Code)> keys) => FlaUI
            ? string.Join(", ", keys.Select(key => "VirtualKeyShort." + key.FlaUI))
            : string.Join(", ", keys.Select(key => "0x" + key.Code.ToString("X2", CultureInfo.InvariantCulture)));

        public string IsEnabled(string element) => FlaUI ? $"{element}.IsEnabled" : $"{element}.Current.IsEnabled";

        public string AssertEqual(string expected, string actual) => options.Framework switch
        {
            UiTestRecordTestFramework.NUnit => $"Assert.That({actual}, Is.EqualTo({expected}))",
            UiTestRecordTestFramework.MSTest => $"Assert.AreEqual({expected}, {actual})",
            _ => $"Assert.Equal({expected}, {actual})",
        };

        public string AssertBool(bool expected, string actual) => options.Framework switch
        {
            UiTestRecordTestFramework.NUnit => $"Assert.That({actual}, {(expected ? "Is.True" : "Is.False")})",
            UiTestRecordTestFramework.MSTest => $"Assert.{(expected ? "IsTrue" : "IsFalse")}({actual})",
            _ => $"Assert.{(expected ? "True" : "False")}({actual})",
        };

        public string File(string body)
        {
            var text = new StringBuilder();
            string app = Comment(options.AppName is { Length: > 0 } name ? name : "the app");
            text.AppendLine($"// A UI test recorded in WpfStudio from {app}. Each step says what was done and how the test finds the element.");
            text.AppendLine("// Steps marked weak find their element by its text or its position, which break more easily: give those elements an AutomationId.");
            text.AppendLine(FlaUI
                ? $"// It drives the app with FlaUI: the project needs the {UiTestRecordTestProjects.FlaUIPackage} package."
                : "// It drives the app with System.Windows.Automation: the project needs to target Windows with UseWPF or UseWindowsForms.");
            text.AppendLine("#nullable enable");
            text.AppendLine();
            foreach (string space in Usings()) text.AppendLine($"using {space};");
            text.AppendLine();
            text.AppendLine($"namespace {UiTestRecordNames.Namespace(options.Namespace)};");
            text.AppendLine();
            if (options.Framework == UiTestRecordTestFramework.NUnit) text.AppendLine("[TestFixture]");
            if (options.Framework == UiTestRecordTestFramework.MSTest) text.AppendLine("[TestClass]");
            text.AppendLine($"public class {options.ClassName}");
            text.AppendLine("{");
            text.AppendLine("    /// <summary>The app the test starts. Change it when the app is built somewhere else.</summary>");
            text.AppendLine($"    private const string AppPath = {Literal(options.AppPath)};");
            text.AppendLine();
            text.AppendLine("    /// <summary>How long a step waits for its element, and a check for the value it expects, before the test fails.</summary>");
            text.AppendLine("    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);");
            text.AppendLine("    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);");
            text.AppendLine();
            if (FlaUI)
            {
                text.AppendLine("    private UIA3Automation _automation = null!;");
                text.AppendLine("    private global::FlaUI.Core.Application _app = null!;");
            }
            else text.AppendLine("    private Process _app = null!;");
            text.AppendLine();
            text.AppendLine(options.Framework switch
            {
                UiTestRecordTestFramework.NUnit => "    [Test]",
                UiTestRecordTestFramework.MSTest => "    [TestMethod]",
                _ => "    [Fact]",
            });
            text.AppendLine($"    public async Task {options.MethodName}()");
            text.AppendLine("    {");
            if (FlaUI)
            {
                text.AppendLine("        _automation = new UIA3Automation();");
                text.AppendLine("        _app = global::FlaUI.Core.Application.Launch(AppPath);");
            }
            else
                text.AppendLine("        _app = Process.Start(new ProcessStartInfo(AppPath) { UseShellExecute = false }) ?? throw new InvalidOperationException($\"Could not start {AppPath}.\");");
            text.AppendLine("        try");
            text.AppendLine("        {");
            text.Append(body);
            text.AppendLine("        }");
            text.AppendLine("        finally");
            text.AppendLine("        {");
            if (FlaUI)
            {
                text.AppendLine("            _app.Close();");
                text.AppendLine("            _app.Dispose();");
                text.AppendLine("            _automation.Dispose();");
            }
            else
            {
                text.AppendLine("            if (!_app.HasExited)");
                text.AppendLine("            {");
                text.AppendLine("                _app.CloseMainWindow();");
                text.AppendLine("                if (!_app.WaitForExit(5000)) _app.Kill();");
                text.AppendLine("            }");
                text.AppendLine("            _app.Dispose();");
            }
            text.AppendLine("        }");
            text.AppendLine("    }");
            foreach (string helper in HelperOrder)
            {
                if (!_used.Contains(helper)) continue;
                text.AppendLine();
                text.Append(FlaUI ? FlaUIHelper(helper) : UiAutomationHelper(helper));
            }
            text.AppendLine("}");
            return text.ToString();
        }

        private IEnumerable<string> Usings()
        {
            yield return "System";
            yield return "System.Collections.Generic";
            if (!FlaUI) yield return "System.Diagnostics";
            yield return "System.Linq";
            if (!FlaUI && (_used.Contains("SetCursorPos") || _used.Contains("keybd_event"))) yield return "System.Runtime.InteropServices";
            yield return "System.Threading.Tasks";
            if (FlaUI)
            {
                yield return "FlaUI.Core.AutomationElements";
                yield return "FlaUI.Core.Conditions";
                yield return "FlaUI.Core.Definitions";
                yield return "FlaUI.Core.WindowsAPI";
                yield return "FlaUI.UIA3";
            }
            else yield return "System.Windows.Automation";
            yield return options.Framework switch
            {
                UiTestRecordTestFramework.NUnit => "NUnit.Framework",
                UiTestRecordTestFramework.MSTest => "Microsoft.VisualStudio.TestTools.UnitTesting",
                _ => "Xunit",
            };
        }

        private static readonly string[] HelperOrder =
        [
            "WaitForAsync", "TopLevel", "Describe", "WindowAsync", "GoneAsync", "Find", "FindAsync", "FindPath", "FindPathAsync", "FocusElement",
            "ClickElement", "SetText", "Secret", "SelectItemAsync", "SetToggle", "Press", "TextOf", "IsChecked", "IsVisible", "ItemCount",
            "ClickAt", "SetCursorPos", "mouse_event", "keybd_event",
        ];

        private const string WaitFor = """
                /// <summary>Reads until <paramref name="done"/> holds or <see cref="Timeout"/> passes, and returns the last value read, so a check can show what it saw.</summary>
                private static async Task<T> WaitForAsync<T>(Func<T> read, Func<T, bool> done)
                {
                    var deadline = DateTime.UtcNow + Timeout;
                    while (true)
                    {
                        Exception? error = null;
                        T value = default!;
                        try
                        {
                            value = read();
                            if (done(value)) return value;
                        }
                        catch (Exception ex)
                        {
                            // The element can go away while it is read; the next try looks again.
                            error = ex;
                        }
                        if (DateTime.UtcNow >= deadline)
                        {
                            if (error is not null) throw new InvalidOperationException("The app did not answer in time.", error);
                            return value;
                        }
                        await Task.Delay(PollInterval);
                    }
                }

            """;

        private const string DescribeText = """
                private static string Describe(string? title, string? automationId) =>
                    automationId is not null ? $"'{automationId}'" : title is not null ? $"'{title}'" : "of the app";

            """;

        private const string SecretText = """
                /// <summary>A password the test types, read from an environment variable so it is never written in the test.</summary>
                private static string Secret(string variable) =>
                    Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value
                        ? value
                        : throw new InvalidOperationException($"Set the environment variable {variable} to the password this test types.");

            """;

        private static string FlaUIHelper(string name) => name switch
        {
            "WaitForAsync" => WaitFor,
            "Describe" => DescribeText,
            "Secret" => SecretText,
            "TopLevel" => """
                    /// <summary>The app's top-level windows, including its popups and menus.</summary>
                    private AutomationElement[] TopLevel() =>
                        _automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(_app.ProcessId));

                """,
            "WindowAsync" => """
                    private async Task<AutomationElement> WindowAsync(string? title, string? automationId)
                    {
                        var found = await WaitForAsync(() => TopLevel().FirstOrDefault(element => automationId is not null
                            ? element.Properties.AutomationId.ValueOrDefault == automationId
                            : title is null || element.Properties.Name.ValueOrDefault == title), element => element is not null);
                        return found ?? throw new InvalidOperationException($"No window {Describe(title, automationId)} appeared within {Timeout.TotalSeconds} seconds.");
                    }

                """,
            "GoneAsync" => """
                    private async Task GoneAsync(string? title, string? automationId)
                    {
                        bool gone = await WaitForAsync(() => !TopLevel().Any(element => automationId is not null
                            ? element.Properties.AutomationId.ValueOrDefault == automationId
                            : element.Properties.Name.ValueOrDefault == title), closed => closed);
                        if (!gone) throw new InvalidOperationException($"Window {Describe(title, automationId)} was still open after {Timeout.TotalSeconds} seconds.");
                    }

                """,
            "Find" => """
                    /// <summary>The first element that matches, in the window or in another of the app's windows such as a popup; null when none does yet.</summary>
                    private AutomationElement? Find(AutomationElement window, Func<ConditionFactory, ConditionBase> condition)
                    {
                        foreach (var root in TopLevel().Prepend(window))
                        {
                            try
                            {
                                if (root.FindFirstDescendant(condition) is { } element) return element;
                            }
                            catch (Exception)
                            {
                                // The window closed while it was searched.
                            }
                        }
                        return null;
                    }

                """,
            "FindAsync" => """
                    private async Task<AutomationElement> FindAsync(AutomationElement window, Func<ConditionFactory, ConditionBase> condition, string description)
                    {
                        var found = await WaitForAsync(() => Find(window, condition), element => element is not null);
                        return found ?? throw new InvalidOperationException($"Could not find {description} within {Timeout.TotalSeconds} seconds.");
                    }

                """,
            "FindPath" => """
                    /// <summary>The element at a position: for each step down from the window, the child of that control type at that index.</summary>
                    private static AutomationElement? FindPath(AutomationElement window, params (ControlType Type, int Index)[] path)
                    {
                        AutomationElement? current = window;
                        foreach (var (type, index) in path)
                        {
                            var children = current.FindAllChildren(cf => cf.ByControlType(type));
                            current = index < children.Length ? children[index] : null;
                            if (current is null) return null;
                        }
                        return current;
                    }

                """,
            "FindPathAsync" => """
                    private static async Task<AutomationElement> FindPathAsync(AutomationElement window, string description, params (ControlType Type, int Index)[] path)
                    {
                        var found = await WaitForAsync(() => FindPath(window, path), element => element is not null);
                        return found ?? throw new InvalidOperationException($"Could not find {description} within {Timeout.TotalSeconds} seconds.");
                    }

                """,
            "FocusElement" => """
                    /// <summary>Moves the keyboard focus as a click would, so a text box the user left updates its binding first.</summary>
                    private static void FocusElement(AutomationElement element)
                    {
                        if (element.Properties.IsKeyboardFocusable.ValueOrDefault) element.Focus();
                    }

                """,
            "ClickElement" => """
                    private static void ClickElement(AutomationElement element)
                    {
                        FocusElement(element);
                        if (element.Patterns.Invoke.PatternOrDefault is { } invoke) invoke.Invoke();
                        else if (element.Patterns.ExpandCollapse.PatternOrDefault is { } expand)
                        {
                            if (expand.ExpandCollapseState.ValueOrDefault == ExpandCollapseState.Collapsed) expand.Expand();
                            else expand.Collapse();
                        }
                        else if (element.Patterns.SelectionItem.PatternOrDefault is { } item) item.Select();
                        else element.Click();
                    }

                """,
            "SetText" => """
                    private static void SetText(AutomationElement element, string text)
                    {
                        FocusElement(element);
                        if (element.Patterns.Value.PatternOrDefault is { } value && !value.IsReadOnly.ValueOrDefault)
                        {
                            value.SetValue(text);
                            return;
                        }
                        global::FlaUI.Core.Input.Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
                        global::FlaUI.Core.Input.Keyboard.Type(text);
                    }

                """,
            "SelectItemAsync" => """
                    /// <summary>Selects the item with this text, or when <paramref name="text"/> is null the item at <paramref name="index"/>, opening a combo box first.</summary>
                    private static async Task SelectItemAsync(AutomationElement list, string? text, int index)
                    {
                        FocusElement(list);
                        var expand = list.Patterns.ExpandCollapse.PatternOrDefault;
                        bool opened = false;
                        if (expand is not null && expand.ExpandCollapseState.ValueOrDefault == ExpandCollapseState.Collapsed)
                        {
                            expand.Expand();
                            opened = true;
                        }
                        var item = await WaitForAsync(() =>
                        {
                            var items = list.FindAllChildren().Where(child => child.Patterns.SelectionItem.IsSupported).ToList();
                            return text is not null ? items.FirstOrDefault(child => child.Properties.Name.ValueOrDefault == text) : index < items.Count ? items[index] : null;
                        }, found => found is not null);
                        if (item is null) throw new InvalidOperationException($"Could not find the item {(text is not null ? $"'{text}'" : $"at {index}")} within {Timeout.TotalSeconds} seconds.");
                        item.Patterns.SelectionItem.Pattern.Select();
                        if (opened) expand!.Collapse();
                    }

                """,
            "SetToggle" => """
                    /// <summary>Checks, unchecks or, for null, sets a check box to neither.</summary>
                    private static void SetToggle(AutomationElement element, bool? isChecked)
                    {
                        FocusElement(element);
                        if (element.Patterns.Toggle.PatternOrDefault is { } toggle)
                        {
                            var wanted = isChecked switch { true => ToggleState.On, false => ToggleState.Off, null => ToggleState.Indeterminate };
                            for (int i = 0; i < 3 && toggle.ToggleState.ValueOrDefault != wanted; i++) toggle.Toggle();
                        }
                        else if (isChecked == true && element.Patterns.SelectionItem.PatternOrDefault is { } item) item.Select();
                        else element.Click();
                    }

                """,
            "Press" => """
                    /// <summary>Presses the keys together, such as Ctrl and S, in the window that has the focus.</summary>
                    private static void Press(params VirtualKeyShort[] keys) => global::FlaUI.Core.Input.Keyboard.TypeSimultaneously(keys);

                """,
            "TextOf" => """
                    /// <summary>A text box's text, a list's selected item, or the element's name.</summary>
                    private static string TextOf(AutomationElement element)
                    {
                        if (element.Patterns.Value.PatternOrDefault is { } value) return value.Value.ValueOrDefault ?? "";
                        if (element.Patterns.Selection.PatternOrDefault is { } selection)
                            return selection.Selection.ValueOrDefault?.FirstOrDefault()?.Properties.Name.ValueOrDefault ?? "";
                        return element.Properties.Name.ValueOrDefault ?? "";
                    }

                """,
            "IsChecked" => """
                    private static bool IsChecked(AutomationElement element) =>
                        element.Patterns.Toggle.PatternOrDefault is { } toggle
                            ? toggle.ToggleState.ValueOrDefault == ToggleState.On
                            : element.Patterns.SelectionItem.PatternOrDefault is { } item && item.IsSelected.ValueOrDefault;

                """,
            "IsVisible" => """
                    private static bool IsVisible(AutomationElement? element) => element is not null && !element.Properties.IsOffscreen.ValueOrDefault;

                """,
            "ItemCount" => """
                    /// <summary>A data grid's rows, or the items a list, combo box or tab control offers.</summary>
                    private static int ItemCount(AutomationElement element) =>
                        element.Patterns.Grid.PatternOrDefault is { } grid
                            ? grid.RowCount.ValueOrDefault
                            : element.FindAllChildren().Count(child => child.Patterns.SelectionItem.IsSupported);

                """,
            _ => "",
        };

        private static string UiAutomationHelper(string name) => name switch
        {
            "WaitForAsync" => WaitFor,
            "Describe" => DescribeText,
            "Secret" => SecretText,
            "TopLevel" => """
                    /// <summary>The app's top-level windows, including its popups and menus.</summary>
                    private IEnumerable<AutomationElement> TopLevel() =>
                        AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, _app.Id)).Cast<AutomationElement>();

                """,
            "WindowAsync" => """
                    private async Task<AutomationElement> WindowAsync(string? title, string? automationId)
                    {
                        var found = await WaitForAsync(() => TopLevel().FirstOrDefault(element => automationId is not null
                            ? element.Current.AutomationId == automationId
                            : title is null || element.Current.Name == title), element => element is not null);
                        return found ?? throw new InvalidOperationException($"No window {Describe(title, automationId)} appeared within {Timeout.TotalSeconds} seconds.");
                    }

                """,
            "GoneAsync" => """
                    private async Task GoneAsync(string? title, string? automationId)
                    {
                        bool gone = await WaitForAsync(() => !TopLevel().Any(element => automationId is not null
                            ? element.Current.AutomationId == automationId
                            : element.Current.Name == title), closed => closed);
                        if (!gone) throw new InvalidOperationException($"Window {Describe(title, automationId)} was still open after {Timeout.TotalSeconds} seconds.");
                    }

                """,
            "Find" => """
                    /// <summary>The first element that matches, in the window or in another of the app's windows such as a popup; null when none does yet.</summary>
                    private AutomationElement? Find(AutomationElement window, Condition condition)
                    {
                        foreach (var root in TopLevel().Prepend(window))
                        {
                            try
                            {
                                if (root.FindFirst(TreeScope.Descendants, condition) is { } element) return element;
                            }
                            catch (Exception)
                            {
                                // The window closed while it was searched.
                            }
                        }
                        return null;
                    }

                """,
            "FindAsync" => """
                    private async Task<AutomationElement> FindAsync(AutomationElement window, Condition condition, string description)
                    {
                        var found = await WaitForAsync(() => Find(window, condition), element => element is not null);
                        return found ?? throw new InvalidOperationException($"Could not find {description} within {Timeout.TotalSeconds} seconds.");
                    }

                """,
            "FindPath" => """
                    /// <summary>The element at a position: for each step down from the window, the child of that control type at that index.</summary>
                    private static AutomationElement? FindPath(AutomationElement window, params (ControlType Type, int Index)[] path)
                    {
                        AutomationElement? current = window;
                        foreach (var (type, index) in path)
                        {
                            var children = current.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, type));
                            current = index < children.Count ? children[index] : null;
                            if (current is null) return null;
                        }
                        return current;
                    }

                """,
            "FindPathAsync" => """
                    private static async Task<AutomationElement> FindPathAsync(AutomationElement window, string description, params (ControlType Type, int Index)[] path)
                    {
                        var found = await WaitForAsync(() => FindPath(window, path), element => element is not null);
                        return found ?? throw new InvalidOperationException($"Could not find {description} within {Timeout.TotalSeconds} seconds.");
                    }

                """,
            "FocusElement" => """
                    /// <summary>Moves the keyboard focus as a click would, so a text box the user left updates its binding first.</summary>
                    private static void FocusElement(AutomationElement element)
                    {
                        if (element.Current.IsKeyboardFocusable) element.SetFocus();
                    }

                """,
            "ClickElement" => """
                    private static void ClickElement(AutomationElement element)
                    {
                        FocusElement(element);
                        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out object invoke)) ((InvokePattern)invoke).Invoke();
                        else if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object expand))
                        {
                            var pattern = (ExpandCollapsePattern)expand;
                            if (pattern.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) pattern.Expand();
                            else pattern.Collapse();
                        }
                        else if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object item)) ((SelectionItemPattern)item).Select();
                        else ClickAt(element);
                    }

                """,
            "SetText" => """
                    private static void SetText(AutomationElement element, string text)
                    {
                        FocusElement(element);
                        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out object value) && !((ValuePattern)value).Current.IsReadOnly)
                            ((ValuePattern)value).SetValue(text);
                        else throw new InvalidOperationException($"{element.Current.Name} does not take text through UI Automation.");
                    }

                """,
            "SelectItemAsync" => """
                    /// <summary>Selects the item with this text, or when <paramref name="text"/> is null the item at <paramref name="index"/>, opening a combo box first.</summary>
                    private static async Task SelectItemAsync(AutomationElement list, string? text, int index)
                    {
                        FocusElement(list);
                        ExpandCollapsePattern? expand = list.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object pattern) ? (ExpandCollapsePattern)pattern : null;
                        bool opened = false;
                        if (expand is not null && expand.Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
                        {
                            expand.Expand();
                            opened = true;
                        }
                        var item = await WaitForAsync(() =>
                        {
                            var items = list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.IsSelectionItemPatternAvailableProperty, true))
                                .Cast<AutomationElement>().ToList();
                            return text is not null ? items.FirstOrDefault(child => child.Current.Name == text) : index < items.Count ? items[index] : null;
                        }, found => found is not null);
                        if (item is null) throw new InvalidOperationException($"Could not find the item {(text is not null ? $"'{text}'" : $"at {index}")} within {Timeout.TotalSeconds} seconds.");
                        ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                        if (opened) expand!.Collapse();
                    }

                """,
            "SetToggle" => """
                    /// <summary>Checks, unchecks or, for null, sets a check box to neither.</summary>
                    private static void SetToggle(AutomationElement element, bool? isChecked)
                    {
                        FocusElement(element);
                        if (element.TryGetCurrentPattern(TogglePattern.Pattern, out object pattern))
                        {
                            var toggle = (TogglePattern)pattern;
                            var wanted = isChecked switch { true => ToggleState.On, false => ToggleState.Off, null => ToggleState.Indeterminate };
                            for (int i = 0; i < 3 && toggle.Current.ToggleState != wanted; i++) toggle.Toggle();
                        }
                        else if (isChecked == true && element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object item)) ((SelectionItemPattern)item).Select();
                        else ClickAt(element);
                    }

                """,
            "Press" => """
                    /// <summary>Presses the keys together, given as Windows virtual-key codes, in the window that has the focus.</summary>
                    private static void Press(params byte[] keys)
                    {
                        foreach (byte key in keys) keybd_event(key, 0, 0, UIntPtr.Zero);
                        for (int i = keys.Length - 1; i >= 0; i--) keybd_event(keys[i], 0, 0x0002, UIntPtr.Zero);
                    }

                """,
            "TextOf" => """
                    /// <summary>A text box's text, a list's selected item, or the element's name.</summary>
                    private static string TextOf(AutomationElement element)
                    {
                        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out object value)) return ((ValuePattern)value).Current.Value ?? "";
                        if (element.TryGetCurrentPattern(SelectionPattern.Pattern, out object selection))
                            return ((SelectionPattern)selection).Current.GetSelection().FirstOrDefault()?.Current.Name ?? "";
                        return element.Current.Name ?? "";
                    }

                """,
            "IsChecked" => """
                    private static bool IsChecked(AutomationElement element) =>
                        element.TryGetCurrentPattern(TogglePattern.Pattern, out object toggle)
                            ? ((TogglePattern)toggle).Current.ToggleState == ToggleState.On
                            : element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object item) && ((SelectionItemPattern)item).Current.IsSelected;

                """,
            "IsVisible" => """
                    private static bool IsVisible(AutomationElement? element) => element is not null && !element.Current.IsOffscreen;

                """,
            "ItemCount" => """
                    /// <summary>A data grid's rows, or the items a list, combo box or tab control offers.</summary>
                    private static int ItemCount(AutomationElement element) =>
                        element.TryGetCurrentPattern(GridPattern.Pattern, out object grid)
                            ? ((GridPattern)grid).Current.RowCount
                            : element.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.IsSelectionItemPatternAvailableProperty, true)).Count;

                """,
            "ClickAt" => """
                    /// <summary>Clicks the middle of an element with the mouse, for an element that offers no pattern to act through.</summary>
                    private static void ClickAt(AutomationElement element)
                    {
                        var point = element.GetClickablePoint();
                        SetCursorPos((int)point.X, (int)point.Y);
                        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                    }

                """,
            "SetCursorPos" => """
                    [DllImport("user32.dll")]
                    private static extern bool SetCursorPos(int x, int y);

                """,
            "mouse_event" => """
                    [DllImport("user32.dll")]
                    private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extraInfo);

                """,
            "keybd_event" => """
                    [DllImport("user32.dll")]
                    private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extraInfo);

                """,
            _ => "",
        };
    }
}
