using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Import;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.Api.Testing;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// What can be done with a value in the response's JSON tree: copy it or its path, test it, or capture it into a variable.
/// </summary>
public sealed partial class ResponseTreeViewModel : ObservableRecipient
{
    private readonly IApiEditorHost _host;
    private readonly ChecksEditorViewModel _checks;

    internal ResponseTreeViewModel(IMessenger messenger, IApiEditorHost host, ChecksEditorViewModel checks)
        : base(messenger)
    {
        _host = host;
        _checks = checks;
    }

    /// <summary>
    /// The response whose tree is shown, or null.
    /// </summary>
    internal ApiResponse? Response { get; set; }

    [RelayCommand]
    private void CopyPath(JsonTreeNode? node)
    {
        if (node is { IsMore: false })
        {
            _host.CopyText(node.Path, "Copied the path " + node.Path);
        }
    }

    [RelayCommand]
    private void CopyValue(JsonTreeNode? node)
    {
        if (node is { IsMore: false } && Response is not null)
        {
            _host.CopyText(JsonTree.ValueAt(Response.Text, node.Path) ?? "", "Copied the value at " + node.Path);
        }
    }

    [RelayCommand]
    private void AddTest(JsonTreeNode? node)
    {
        if (node is not { IsMore: false })
        {
            return;
        }

        var test = JsonNodeChecks.TestFor(node);

        _checks.Add(test);
        Messenger.Send(new ShowRequestSectionMessage(ApiSections.Tests));
        _host.Report($"Added the test: {ResponseTestRules.Describe(test)}. Send again to run it.");
    }

    [RelayCommand]
    private async Task CaptureAsync(JsonTreeNode? node)
    {
        if (node is not { IsMore: false })
        {
            return;
        }

        var answer = await _host.PromptAsync(
            "Capture into a variable",
            $"Each time this request is sent, the value at {node.Path} is stored in the variable:",
            JsonNodeChecks.SuggestVariable(node));
        if (string.IsNullOrWhiteSpace(answer))
        {
            return;
        }

        var variable = answer.Trim();

        _checks.Add(new ResponseCapture
        {
            Variable = variable,
            Source = CaptureSource.JsonValue,
            Expression = node.Path,
            Secret = PostmanScripts.LooksSecret(variable),
        });
        Messenger.Send(new ShowRequestSectionMessage(ApiSections.Tests));
        _host.Report($"Added a capture into {{{{{variable}}}}}. It is stored when the request is next sent.");
    }
}
