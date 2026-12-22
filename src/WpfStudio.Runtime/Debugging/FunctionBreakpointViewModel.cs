using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Contracts.Debugging;

namespace WpfStudio.Runtime.Debugging;

/// <summary>
/// A breakpoint on every method with a name, wherever it is. netcoredbg matches the name's trailing parts, so <c>Save</c>,
/// <c>Order.Save</c> and <c>Shop.Order.Save</c> all work; <c>App.dll!Save</c> limits it to one module.
/// </summary>
public sealed partial class FunctionBreakpointViewModel : ObservableObject
{
    public required string Name { get; init; }

    [ObservableProperty]
    public partial string Condition { get; set; } = "";

    [ObservableProperty]
    public partial bool Enabled { get; set; } = true;

    [ObservableProperty]
    public partial string Status { get; set; } = "Pending";

    public FunctionBreakpoint ToModel() => new(Name, Condition.Length == 0 ? null : Condition, Enabled);

    /// <summary>The adapter's answer to <c>setFunctionBreakpoints</c>.</summary>
    internal void Apply(FunctionBreakpointAnswer answer) => Status = answer.Verified ? "Bound" : answer.Message ?? "Pending · not loaded yet";
}
