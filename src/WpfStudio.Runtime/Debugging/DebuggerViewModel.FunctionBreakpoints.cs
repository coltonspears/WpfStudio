using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts.Debugging;

namespace WpfStudio.Runtime.Debugging;

/// <summary>Breaking at a function by name, and clearing every breakpoint at once.</summary>
public sealed partial class DebuggerViewModel
{
    private readonly HashSet<FunctionBreakpointViewModel> observedFunctions = [];
    private bool functionsSubscribed;
    private FunctionBreakpoint[] startingFunctions = [];

    public ObservableCollection<FunctionBreakpointViewModel> FunctionBreakpoints => store.FunctionBreakpoints;

    /// <summary>The name typed for a new function breakpoint.</summary>
    [ObservableProperty]
    public partial string FunctionBreakpointName { get; set; } = "";

    [ObservableProperty]
    public partial FunctionBreakpointViewModel? SelectedFunctionBreakpoint { get; set; }

    /// <summary>False once an adapter has said it cannot break at a function; before any session it is not known, so they can be set up.</summary>
    public bool CanUseFunctionBreakpoints => !AdapterCapabilities.IsKnown || AdapterCapabilities.FunctionBreakpoints;

    public string FunctionBreakpointToolTip => CanUseFunctionBreakpoints
        ? "Break whenever a method with this name is called, such as Save, Order.Save or App.dll!Order.Save. Enter adds it."
        : DebugRequests.NoFunctionBreakpoints;

    [RelayCommand]
    private Task AddFunctionBreakpointAsync() => GuardAsync(async () =>
    {
        var name = FunctionBreakpointName.Trim();
        if (name.Length == 0) return;
        if (!CanUseFunctionBreakpoints)
        {
            Error = DebugRequests.NoFunctionBreakpoints;
            return;
        }
        FunctionBreakpointName = "";
        if (FunctionBreakpoints.FirstOrDefault(item => item.Name == name) is { } existing)
        {
            SelectedFunctionBreakpoint = existing;
            existing.Enabled = true;
            return;
        }
        var added = new FunctionBreakpointViewModel { Name = name };
        FunctionBreakpoints.Add(added);
        SelectedFunctionBreakpoint = added;
        await SaveAndApplyFunctionBreakpointsAsync();
    });

    [RelayCommand]
    private Task RemoveFunctionBreakpointAsync() => GuardAsync(async () =>
    {
        if (SelectedFunctionBreakpoint is not { } selected || !FunctionBreakpoints.Remove(selected)) return;
        SelectedFunctionBreakpoint = FunctionBreakpoints.FirstOrDefault();
        await SaveAndApplyFunctionBreakpointsAsync();
    });

    /// <summary>Removes every source and function breakpoint of the workspace. The caller confirms first: they are saved with it.</summary>
    public Task RemoveAllBreakpointsAsync() => GuardAsync(async () =>
    {
        var files = store.Files.ToArray();
        Breakpoints.Clear();
        FunctionBreakpoints.Clear();
        SelectedBreakpoint = null;
        SelectedFunctionBreakpoint = null;
        await store.SaveAsync();
        if (!IsActive) return;
        foreach (var path in files) await ApplyFileBreakpointsAsync(path);
        await ApplyFunctionBreakpointsAsync();
    });

    /// <summary>Follows the list, so ticking a breakpoint on or off saves it and tells a running session.</summary>
    private void ObserveFunctionBreakpoints()
    {
        if (!functionsSubscribed)
        {
            FunctionBreakpoints.CollectionChanged += FunctionBreakpointsChanged;
            functionsSubscribed = true;
        }
        foreach (var removed in observedFunctions.Where(item => !FunctionBreakpoints.Contains(item)).ToArray())
        {
            removed.PropertyChanged -= FunctionBreakpointChanged;
            observedFunctions.Remove(removed);
        }
        foreach (var added in FunctionBreakpoints.Where(observedFunctions.Add)) added.PropertyChanged += FunctionBreakpointChanged;
    }

    private void FunctionBreakpointsChanged(object? sender, NotifyCollectionChangedEventArgs e) => ObserveFunctionBreakpoints();

    internal void DetachFunctionBreakpoints()
    {
        if (functionsSubscribed)
        {
            FunctionBreakpoints.CollectionChanged -= FunctionBreakpointsChanged;
            functionsSubscribed = false;
        }
        foreach (var item in observedFunctions)
            item.PropertyChanged -= FunctionBreakpointChanged;
        observedFunctions.Clear();
    }

    private void FunctionBreakpointChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FunctionBreakpointViewModel.Enabled) or nameof(FunctionBreakpointViewModel.Condition)) _ = GuardAsync(SaveAndApplyFunctionBreakpointsAsync);
    }

    private async Task SaveAndApplyFunctionBreakpointsAsync()
    {
        await store.SaveAsync();
        await ApplyFunctionBreakpointsAsync();
    }

    /// <summary>Sends every enabled function breakpoint to a running session. An adapter without them is sent nothing, and each says so.</summary>
    private async Task ApplyFunctionBreakpointsAsync()
    {
        if (!IsActive) return;
        var items = FunctionBreakpoints.ToArray();
        if (!AdapterCapabilities.FunctionBreakpoints)
        {
            foreach (var item in items) item.Status = "Not supported by the debugger in use";
            return;
        }
        var enabled = items.Where(item => item.Enabled).ToArray();
        var answers = await Requests.SetFunctionBreakpointsAsync(enabled.Select(item => item.ToModel()));
        foreach (var item in items.Where(item => !item.Enabled)) item.Status = "Disabled";
        foreach (var (item, answer) in enabled.Zip(answers)) item.Apply(answer);
    }

    /// <summary>Sent while the session starts, before the program runs, so a function called at once still stops.</summary>
    private static async Task ConfigureFunctionBreakpointsAsync(DebugRequests starting, DebugCapabilities capabilities, FunctionBreakpoint[] functions, CancellationToken cancellationToken)
    {
        if (!capabilities.FunctionBreakpoints || !functions.Any(item => item.Enabled)) return;
        await starting.SetFunctionBreakpointsAsync(functions, cancellationToken).ConfigureAwait(false);
    }
}
