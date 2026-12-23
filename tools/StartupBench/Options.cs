using System.Globalization;

/// <summary>What to measure, from the command line.</summary>
internal sealed record Options(string Solution, string Host, string Label, int Tabs, bool Refresh, bool Reports, string? Output, nint? Processors, TimeSpan? Later)
{
    public const string Usage = "Usage: StartupBench --solution <sln|slnx|slnf|csproj> --host <WpfStudio.WorkspaceHost.dll or .exe>"
        + " [--tabs 8] [--no-refresh] [--processors <hex mask>] [--later <seconds>] [--reports] [--label name] [--out result.json]";

    public static Options? Parse(string[] args)
    {
        string? solution = null, host = null, output = null;
        string label = "run";
        int tabs = 8;
        bool refresh = true, reports = false;
        nint? processors = null;
        TimeSpan? later = null;
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--solution":
                        solution = Path.GetFullPath(args[++i]);
                        break;
                    case "--host":
                        host = Path.GetFullPath(args[++i]);
                        break;
                    case "--out":
                        output = Path.GetFullPath(args[++i]);
                        break;
                    case "--label":
                        label = args[++i];
                        break;
                    case "--tabs":
                        tabs = int.Parse(args[++i], CultureInfo.InvariantCulture);
                        break;
                    case "--processors":
                        processors = (nint)Convert.ToInt64(args[++i], 16);
                        break;
                    case "--later":
                        later = TimeSpan.FromSeconds(double.Parse(args[++i], CultureInfo.InvariantCulture));
                        break;
                    case "--no-refresh":
                        refresh = false;
                        break;
                    case "--reports":
                        reports = true;
                        break;
                    default:
                        Console.Error.WriteLine("Unknown argument " + args[i]);
                        return null;
                }
            }
        }
        catch (Exception exception) when (exception is IndexOutOfRangeException or FormatException or OverflowException or ArgumentException)
        {
            Console.Error.WriteLine(exception.Message);
            return null;
        }
        return solution is null || host is null ? null : new(solution, host, label, tabs, refresh, reports, output, processors, later);
    }
}
