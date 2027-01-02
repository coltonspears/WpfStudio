using System.IO;
using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Packages;

// Usage: VsixReport [--ranking] [--all] <file.vsix or folder>...
var showRanking = args.Contains("--ranking");
var showAll = args.Contains("--all");
var files = args
    .Where(arg => !arg.StartsWith("--", StringComparison.Ordinal))
    .SelectMany(path => Directory.Exists(path) ? Directory.GetFiles(path, "*.vsix", SearchOption.AllDirectories) : [path])
    .Order(StringComparer.OrdinalIgnoreCase)
    .ToList();
if (files.Count == 0)
{
    Console.Error.WriteLine("Usage: VsixReport [--ranking] [--all] <file.vsix or folder>...");

    return 2;
}

var standIns = Directory.GetFiles(AppContext.BaseDirectory, "WpfStudio.VisualStudio*.dll");
using var catalog = PlatformCatalog.OfThisProcess(standIns);
var analyzer = new CompatibilityAnalyzer(catalog);
var wanted = new Dictionary<string, HashSet<string>>();
foreach (var file in files)
{
    try
    {
        var contents = VsixInspector.Inspect(file);
        var report = analyzer.Analyze(contents);
        Print(contents, report);
        foreach (var finding in report.Findings.Where(finding => finding.Support >= ApiSupport.Unsupported && finding.IsInOwnCode))
        {
            wanted.TryAdd(finding.Use.DisplayName, []);
            wanted[finding.Use.DisplayName].Add(contents.Manifest.DisplayName);
        }
    }
    catch (InvalidVsixException error)
    {
        Console.WriteLine($"## {Path.GetFileName(file)}\n  {error.Message}\n");
    }
}

if (showRanking)
{
    Console.WriteLine("## Missing, by the number of extensions that use it");
    foreach (var (name, users) in wanted.OrderByDescending(item => item.Value.Count).ThenBy(item => item.Key, StringComparer.Ordinal))
    {
        Console.WriteLine($"{users.Count,4}  {name}");
    }
}

return 0;

void Print(VsixContents contents, CompatibilityReport report)
{
    var manifest = contents.Manifest;
    var registration = contents.Registration;
    Console.WriteLine($"## {manifest.DisplayName} {manifest.Version} by {manifest.Publisher}");
    Console.WriteLine($"  {report.Verdict}: {report.Summary}");
    var license = contents.LicenseText
        .Split('\n')
        .Select(line => line.Trim())
        .FirstOrDefault(line => line.Length > 0);
    var signature = contents.IsSigned ? "signed" : "not signed";
    Console.WriteLine($"  {contents.Files.Count} files, {contents.Assemblies.Count} assemblies, {signature}, licence file: {license ?? "none"}");
    Console.WriteLine($"  packages {registration.Packages.Count}, commands {contents.Menus.Sum(menu => menu.Table.Buttons.Count)}, tool windows {registration.ToolWindows.Count}, options pages {registration.OptionsPages.Count}, editor parts {contents.Parts.Count}, generators {registration.Generators.Count}, themes {registration.Themes.Count}, grammars {registration.Grammars.Count}");
    foreach (var problem in contents.Problems)
    {
        Console.WriteLine($"  ! {problem}");
    }

    if (registration.Unread.Count > 0)
    {
        Console.WriteLine($"  registers what isn't read: {string.Join(", ", registration.Unread)}");
    }

    foreach (var finding in report.Findings.Where(finding => showAll || finding.IsInOwnCode))
    {
        Console.WriteLine($"  {finding.Support,-11} {finding.Use.DisplayName}{(finding.Use.Kind == ApiUseKind.Method ? " " + finding.Use.Signature : "")} {finding.Note} [{string.Join(", ", finding.UsedBy)}]");
    }

    Console.WriteLine();
}
