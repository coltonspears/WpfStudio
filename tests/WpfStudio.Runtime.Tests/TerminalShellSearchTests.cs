using WpfStudio.Contracts;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.Runtime.Tests;

[Collection(ProcessEnvironmentCollection.Name)]
public sealed class TerminalShellSearchTests
{
    [Fact]
    public async Task TerminalViewModelDoesNotProbeCurrentDirectoryForEmptyPathSegments()
    {
        var tempDir = Directory.CreateTempSubdirectory("WpfStudio-TermPath-").FullName;
        var originalCwd = Environment.CurrentDirectory;
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            var fakePwsh = Path.Combine(tempDir, "pwsh.exe");
            await File.WriteAllTextAsync(fakePwsh, "");
            Environment.CurrentDirectory = tempDir;
            Environment.SetEnvironmentVariable("PATH", $"{Path.PathSeparator}{Path.PathSeparator}");

            await using var vm = new TerminalViewModel(new InlineDispatcher());
            Assert.DoesNotContain(vm.Shells, shell => string.Equals(shell.Executable, fakePwsh, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Environment.CurrentDirectory = originalCwd;
            Environment.SetEnvironmentVariable("PATH", originalPath);
            try
            {
                Directory.Delete(tempDir, true);
            }
            catch (IOException) { }
        }
    }

    private sealed class InlineDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();

        public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
        {
            action();
            return Task.CompletedTask;
        }

        public Task<T> InvokeAsync<T>(Func<T> func, CancellationToken cancellationToken = default) => Task.FromResult(func());
    }
}
