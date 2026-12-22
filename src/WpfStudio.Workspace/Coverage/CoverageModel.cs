namespace WpfStudio.Workspace.Coverage;

/// <summary>How a line did in a run: not code, run, never run, or run with some of its branches never taken.</summary>
public enum LineCoverage { None, Covered, Partial, NotCovered }

/// <summary>
/// One line as a coverage report gives it: how often it ran and, for a line with conditions, how many of its branches were taken.
/// <paramref name="Branches"/> is zero for a line without any.
/// </summary>
public readonly record struct CoverageLine(int Number, int Hits, int CoveredBranches = 0, int Branches = 0)
{
    public LineCoverage State => Hits == 0 ? LineCoverage.NotCovered : CoveredBranches < Branches ? LineCoverage.Partial : LineCoverage.Covered;

    /// <summary>
    /// The same line from two reports, or from two parts of one: it ran as often as the most that saw it, and the branches of the report that
    /// knew of most of them count. Two test projects that each take one side of a condition cannot be told from one that takes the same side
    /// twice, so the larger count is kept rather than a sum that could claim more than there are.
    /// </summary>
    public CoverageLine Merge(CoverageLine other) => new(Number, Math.Max(Hits, other.Hits),
        Math.Min(Math.Max(Branches, other.Branches), Math.Max(CoveredBranches, other.CoveredBranches)), Math.Max(Branches, other.Branches));
}

/// <summary>Lines that are code, and of those the ones that ran; the same for branches.</summary>
public readonly record struct CoverageCounts(int Covered, int Coverable, int CoveredBranches, int Branches)
{
    public int Uncovered => Coverable - Covered;
    /// <summary>The share of lines that ran, from 0 to 100; 100 when there is no code to run.</summary>
    public double Percent => Coverable == 0 ? 100 : 100.0 * Covered / Coverable;
    public double? BranchPercent => Branches == 0 ? null : 100.0 * CoveredBranches / Branches;
    public bool IsComplete => Covered == Coverable && CoveredBranches == Branches;

    public static CoverageCounts operator +(CoverageCounts a, CoverageCounts b) =>
        new(a.Covered + b.Covered, a.Coverable + b.Coverable, a.CoveredBranches + b.CoveredBranches, a.Branches + b.Branches);

    public static CoverageCounts Of(IEnumerable<CoverageLine> lines)
    {
        int covered = 0, coverable = 0, coveredBranches = 0, branches = 0;
        foreach (var line in lines)
        {
            coverable++;
            if (line.Hits > 0) covered++;
            coveredBranches += line.CoveredBranches;
            branches += line.Branches;
        }
        return new(covered, coverable, coveredBranches, branches);
    }

    /// <summary>"82% of 140 lines", or what there is to say about none.</summary>
    public string Describe() => Coverable == 0 ? "No code" : $"{Format(Percent)} of {Coverable:N0} line{(Coverable == 1 ? "" : "s")}";

    /// <summary>A share as it is shown: whole percents, except that what is almost but not quite all or none does not round to it.</summary>
    public static string Format(double percent) =>
        percent is > 99 and < 100 ? "99%" : percent is > 0 and < 1 ? "<1%" : Math.Round(percent, MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
}

/// <summary>When a file was read at the end of a run, so that a later edit shows: its length and time on disk, and a hash of its text.</summary>
public sealed record FileStamp(long Length, long LastWriteUtcTicks, ulong TextHash);

/// <summary>
/// The lines of one source file that a run reached. <see cref="Lines"/> are ordered by number; <see cref="Stamp"/> is null when the file
/// could not be read after the run, which is the case for a path that is not on this machine.
/// </summary>
public sealed class FileCoverage
{
    private readonly LineCoverage[] _byLine;

    public FileCoverage(string path, bool isLocal, IReadOnlyList<CoverageLine> lines, FileStamp? stamp)
    {
        Path = path;
        IsLocal = isLocal;
        Lines = lines;
        Stamp = stamp;
        Counts = CoverageCounts.Of(lines);
        _byLine = new LineCoverage[lines.Count == 0 ? 1 : lines[^1].Number + 1];
        foreach (var line in lines) if (line.Number > 0) _byLine[line.Number] = line.State;
    }

    public string Path { get; }
    /// <summary>False for a file that is not on this machine, such as one a report from another machine names; it cannot be opened.</summary>
    public bool IsLocal { get; }
    public IReadOnlyList<CoverageLine> Lines { get; }
    public FileStamp? Stamp { get; }
    public CoverageCounts Counts { get; }

    /// <summary>How line <paramref name="number"/> (from 1) did. Cheap enough to ask for every visible line on every paint.</summary>
    public LineCoverage StateOf(int number) => number > 0 && number < _byLine.Length ? _byLine[number] : LineCoverage.None;

    public CoverageLine? LineAt(int number)
    {
        int low = 0, high = Lines.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2, found = Lines[middle].Number;
            if (found == number) return Lines[middle];
            if (found < number) low = middle + 1; else high = middle - 1;
        }
        return null;
    }

    /// <summary>
    /// The first line of the next stretch of code that did not fully run after <paramref name="line"/>, or of the previous one before it.
    /// Lines that are not code do not end a stretch; a line that ran does. Null when there is none in that direction.
    /// </summary>
    public int? NextUncoveredBlock(int line, bool forward)
    {
        var starts = new List<int>();
        bool inside = false;
        foreach (var each in Lines)
        {
            bool uncovered = each.State is LineCoverage.NotCovered or LineCoverage.Partial;
            if (uncovered && !inside) starts.Add(each.Number);
            inside = uncovered;
        }
        if (forward) return starts.Find(start => start > line) is var next and > 0 ? next : null;
        // Backward from inside a stretch goes to its start first, as a caret placed in it would expect.
        var before = starts.FindLast(start => start < line);
        return before > 0 ? before : null;
    }

    /// <summary>Whether <paramref name="text"/> is the text the run saw. Line ends do not count: an editor may change them.</summary>
    public bool Matches(string text) => Stamp is { } stamp && CoverageText.Hash(text) == stamp.TextHash;
}

/// <summary>A method as the report names it, with the lines it owns. Lambdas, iterators and async state machines count as the method they are written in.</summary>
public sealed record CoverageMethod(string Name, string Signature, string Path, IReadOnlyList<CoverageLine> Lines)
{
    public CoverageCounts Counts { get; } = CoverageCounts.Of(Lines);
    public int FirstLine => Lines.Count == 0 ? 0 : Lines[0].Number;
}

/// <summary>A type's lines in one file. A partial type has one part for each file it is written in.</summary>
public sealed record CoverageTypePart(string Path, IReadOnlyList<CoverageLine> Lines);

/// <summary>
/// A type with what ran of it. <paramref name="Name"/> is its name in its namespace, nested types after a dot, generic ones with their
/// parameters as C# writes them (<c>Box&lt;T&gt;</c>, or <c>Box&lt;&gt;</c> when the report does not name them).
/// </summary>
public sealed record CoverageType(string Namespace, string Name, IReadOnlyList<CoverageTypePart> Parts, IReadOnlyList<CoverageMethod> Methods)
{
    public CoverageCounts Counts { get; } = Parts.Select(part => CoverageCounts.Of(part.Lines)).Aggregate(default(CoverageCounts), (a, b) => a + b);
    public string FullName => Namespace.Length == 0 ? Name : Namespace + "." + Name;
}

/// <summary>An assembly the run measured, which is a project of the solution when its sources are there.</summary>
public sealed record CoverageAssembly(string Name, IReadOnlyList<CoverageType> Types)
{
    public CoverageCounts Counts { get; } = Types.Aggregate(default(CoverageCounts), (sum, type) => sum + type.Counts);
}

/// <summary>
/// What one coverage run found, merged from every report it wrote and mapped to the workspace's files. Immutable, so it can be built away from
/// the UI thread and read from anywhere.
/// </summary>
public sealed class CoverageResult
{
    public CoverageResult(DateTimeOffset ranAt, string collector, IReadOnlyList<CoverageAssembly> assemblies, IReadOnlyList<FileCoverage> files)
    {
        RanAt = ranAt;
        Collector = collector;
        Assemblies = assemblies;
        Files = files;
        ByPath = files.ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase);
        // A file built into two assemblies has its lines once here, and in each of them in the tree.
        Counts = files.Aggregate(default(CoverageCounts), (sum, file) => sum + file.Counts);
    }

    public DateTimeOffset RanAt { get; }
    /// <summary>Which collector wrote the reports, in words: "coverlet" or "Microsoft code coverage", or both.</summary>
    public string Collector { get; }
    public IReadOnlyList<CoverageAssembly> Assemblies { get; }
    public IReadOnlyList<FileCoverage> Files { get; }
    public IReadOnlyDictionary<string, FileCoverage> ByPath { get; }
    public CoverageCounts Counts { get; }

    public FileCoverage? For(string path) => ByPath.GetValueOrDefault(path);

    /// <summary>
    /// How much of what was changed is covered. <paramref name="changed"/> gives, by file, the numbers of its lines that differ from the last
    /// commit; lines that are not code do not count.
    /// </summary>
    public ChangedCoverage CoverChanges(IReadOnlyDictionary<string, IReadOnlyCollection<int>> changed)
    {
        int covered = 0, coverable = 0;
        var uncovered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, lines) in changed)
        {
            if (For(path) is not { } file) continue;
            foreach (var number in lines)
            {
                var state = file.StateOf(number);
                if (state == LineCoverage.None) continue;
                coverable++;
                if (state == LineCoverage.NotCovered) uncovered.Add(path); else covered++;
            }
        }
        return new(covered, coverable, uncovered);
    }
}

/// <summary>The changed lines that are code, those of them that ran, and the files where some did not.</summary>
public sealed record ChangedCoverage(int Covered, int Coverable, IReadOnlySet<string> FilesWithUncoveredChanges)
{
    public static ChangedCoverage None { get; } = new(0, 0, new HashSet<string>());

    public string Describe() => Coverable == 0 ? "No code you changed since the last commit was measured"
        : $"Lines you changed since the last commit: {Covered:N0} of {Coverable:N0} covered ({CoverageCounts.Format(100.0 * Covered / Coverable)})";
}

/// <summary>The hash a file's text is compared by. Carriage returns are left out, so a change of line ends alone is not an edit.</summary>
public static class CoverageText
{
    public static ulong Hash(string text)
    {
        // FNV-1a: fast, and enough to tell an edited file from the one that ran.
        ulong hash = 14695981039346656037;
        foreach (char c in text)
        {
            if (c == '\r') continue;
            hash = (hash ^ c) * 1099511628211;
        }
        return hash;
    }
}
