using System.Diagnostics;

namespace WpfStudio.Hosting;

/// <summary>What every process the studio launches has in common, whatever it then talks over.</summary>
public static class ProcessLaunch
{
    /// <summary>Start info for a windowless child with redirected output. A managed .dll runs through the dotnet host, an executable directly.</summary>
    public static ProcessStartInfo Create(string program, string workingDirectory, IEnumerable<string> arguments, string? dotNetPath = null)
    {
        var managed = program.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(managed ? dotNetPath ?? "dotnet" : program)
        {
            WorkingDirectory = workingDirectory, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        if (managed) start.ArgumentList.Add(program);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

}
