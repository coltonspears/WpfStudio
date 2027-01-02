using System.Diagnostics;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Debugging;
using Xunit.Abstractions;

namespace WpfStudio.Runtime.Tests;

/// <summary>The view model with netcoredbg and a program it debugs, for what a scripted adapter can only assume.</summary>
public sealed class DebuggerRealSessionTests(ITestOutputHelper output)
{
    private const string Program = """
        using System;
        using System.Collections.Generic;

        internal sealed class Order
        {
            public int Count;
            public string Name = "first";
        }

        internal static class Program
        {
            private static void Main()
            {
                var order = new Order();
                int total = 0;
                for (int i = 0; i < 3; i++)
                {
                    total = Add(total, i + 1); // LOOP
                    order.Count = total;
                }
                Console.WriteLine(order.Count); // AFTER
                var list = new List<int> { 3, 1, 2 };
                list.Sort((a, b) =>
                {
                    return a.CompareTo(b); // INSIDE
                });
                Console.WriteLine(order.Name);
            }

            private static int Add(int a, int b)
            {
                return a + b;
            }
        }
        """;

    [Fact]
    public Task AFileEditedAndSavedWhileItsProgramIsDebuggedKeepsItsPlaces() => OnDispatcherAsync(async post =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "WpfStudio-DebugTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "Program.cs");
        await BuildAsync(folder, source);
        var messenger = new WeakReferenceMessenger();
        var shown = new List<DebuggerSourceMessage>();
        messenger.Register<DebuggerSourceMessage>(this, (_, message) => shown.Add(message));
        await using var model = new DebuggerViewModel(new DebugSession(), post, new NoDebugAdapter(), messenger);
        try
        {
            await model.ToggleBreakpointAsync(source, LineOf(Program, "LOOP"));
            await model.LaunchAsync(new DebugLaunchConfiguration(Path.Combine(folder, "bin", "Debug", "net10.0", "Fixture.dll"), folder));
            await StoppedAtAsync(LineOf(Program, "LOOP"));

            using (var debugged = Process.GetProcessById(model.DebuggedProcessId ?? 0))
            {
                Assert.Equal("dotnet", debugged.ProcessName, ignoreCase: true);
            }

            // An opened value stays open, in the same row, and says when it has changed.
            await Until(() => model.Locals.Any(local => local.Name == "order"));
            var order = model.Locals.Single(local => local.Name == "order");
            order.IsExpanded = true;
            await Until(() => order.Children.Any(child => child.Name == "Count" && child.Value == "0"));
            await model.StepOverCommand.ExecuteAsync(null);
            await StoppedAtAsync(LineOf(Program, "LOOP") + 1);
            await Until(() => model.Locals.Any(local => local is { Name: "total", Value: "1", IsChanged: true }));
            await model.StepOverCommand.ExecuteAsync(null);
            await StoppedAtAsync(LineOf(Program, "LOOP") + 2);
            await Until(() => order.Children.Any(child => child is { Name: "Count", Value: "1", IsChanged: true }));
            Assert.Same(order, model.Locals.Single(local => local.Name == "order"));
            Assert.True(order.IsExpanded);

            // Two lines are added at the top and the file is saved. The breakpoint moves with its statement.
            const string Edited = "// one\n// two\n" + Program;
            model.FollowEdit(source, Program, Edited);
            await File.WriteAllTextAsync(source, Edited);
            var loop = Assert.Single(model.Breakpoints);
            Assert.Equal(LineOf(Edited, "LOOP"), loop.Line);
            await model.ContinueCommand.ExecuteAsync(null);
            await StoppedAtAsync(LineOf(Edited, "LOOP"));

            await model.ToggleBreakpointAsync(source, loop.Line);
            Assert.Empty(model.Breakpoints);
            Assert.True(await model.RunToCursorAsync(source, LineOf(Edited, "AFTER")));
            await StoppedAtAsync(LineOf(Edited, "AFTER"));
            Assert.Equal($"Paused · reached line {LineOf(Edited, "AFTER")}", model.Status);
            await Until(() => model.Locals.Any(local => local is { Name: "total", Value: "6" }));

            // A breakpoint set in the edited text is bound to the statement the program was built with.
            await model.ToggleBreakpointAsync(source, LineOf(Edited, "INSIDE"));
            await model.ContinueCommand.ExecuteAsync(null);
            await StoppedAtAsync(LineOf(Edited, "INSIDE"));
            Assert.Equal(LineOf(Program, "INSIDE"), Assert.Single(model.Breakpoints).BoundProgramLine);

            // What is between the comparison and Main belongs to the library, and is one row.
            Assert.Equal([typeof(DebugFrame), typeof(ExternalFrames), typeof(DebugFrame)], model.StackRows.Select(row => row.GetType()));
            Assert.Contains("Main", model.Frames[^1].Name, StringComparison.Ordinal);
            var values = await model.ReadPinnedAsync(model.SelectedFrame!, ["a", "a + b", "missing"]);
            Assert.NotNull(values);
            Assert.Equal(["a", "a + b"], values.Keys);
            Assert.True(int.Parse(values["a + b"], CultureInfo.InvariantCulture) > int.Parse(values["a"], CultureInfo.InvariantCulture));
        }
        catch (TimeoutException) when (model.Error.Length > 0 || model.Status.Length > 0)
        {
            output.WriteLine($"{model.Status}\n{model.Error}\n{model.Output}\nshown: {string.Join(", ", shown)}");
            throw;
        }
        finally
        {
            await model.StopCommand.ExecuteAsync(null);
        }

        // The editor is asked to show the line the text has it on.
        async Task StoppedAtAsync(int line)
        {
            await Until(() => model.IsStopped && shown.LastOrDefault() is { IsStop: true } last && last.Line == line);
            Assert.Equal(source, shown[^1].Path, ignoreCase: true);
            shown.Clear();
        }
    });

    private static int LineOf(string text, string mark) => Array.FindIndex(text.Split('\n'), line => line.Contains("// " + mark, StringComparison.Ordinal)) + 1;

    private static async Task BuildAsync(string folder, string source)
    {
        await File.WriteAllTextAsync(source, Program);
        await File.WriteAllTextAsync(Path.Combine(folder, "Fixture.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
            </Project>
            """);
        using var build = Process.Start(new ProcessStartInfo("dotnet", "build --nologo --verbosity quiet")
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        })!;
        var text = build.StandardOutput.ReadToEndAsync();
        var error = build.StandardError.ReadToEndAsync();
        await build.WaitForExitAsync();
        Assert.True(build.ExitCode == 0, await text + await error);
    }

    private static async Task Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(45)) throw new TimeoutException("The debugger did not reach the expected state.");
            await Task.Delay(10);
        }
    }

    private static Task OnDispatcherAsync(Func<IUiDispatcher, Task> test)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await test(new DispatcherPost(dispatcher));
                    result.TrySetResult();
                }
                catch (Exception exception)
                {
                    result.TrySetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "Real debugger test"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task.WaitAsync(TimeSpan.FromMinutes(4));
    }

    private sealed class DispatcherPost(Dispatcher dispatcher) : IUiDispatcher
    {
        public void Post(Action action) => dispatcher.BeginInvoke(action);

        public Task InvokeAsync(Action action, CancellationToken cancellationToken = default) =>
            dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).Task;
    }
}
