using System.ComponentModel.Composition;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Text.Tagging;

namespace WpfStudio.Extensions.Host.Editing.Languages.Regions;

/// <summary>
/// What it takes to find the parts of a text that can be folded.
/// </summary>
[Export]
internal sealed class RegionServices
{
    /// <summary>
    /// Finds the marks of extensions.
    /// </summary>
    [Import]
    public required IViewTagAggregatorFactoryService Tags { get; init; }

    /// <summary>
    /// Tells WpfStudio about changes.
    /// </summary>
    [Import]
    public required IMessenger Messenger { get; init; }
}
