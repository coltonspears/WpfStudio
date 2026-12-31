using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Git;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Git;

namespace WpfStudio.App.ViewModels;

/// <summary>Copies where code is, to show it to somebody else: as a web page, a path with its line, or a name in full.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Copies the address of the selected lines, or the caret's, on the web page of the repository.</summary>
    [RelayCommand]
    private Task CopyWebLinkAsync() => GuardAsync(async () =>
    {
        if (await WebLinkAsync() is not { } found) return;
        if (!TryCopy(found.Link.Url)) return;
        var lines = found.Link.FirstLine == found.Link.LastLine ? $"line {found.Link.FirstLine}" : $"lines {found.Link.FirstLine} to {found.Link.LastLine}";
        bool pushed = await Features.GitService.GetPushedToAsync(found.File.Root, found.File.HeadCommit!, _lifetime.Token) is not null;
        Status = pushed
            ? $"Copied the link to {lines} on {found.File.Remote!.HostName}"
            : $"Copied the link to {lines} on {found.File.Remote!.HostName}. It opens once your last commit is pushed";
    });

    [RelayCommand]
    private Task OpenWebLinkAsync() => GuardAsync(async () =>
    {
        if (await WebLinkAsync() is { } found) _desktop.OpenUrl(found.Link.Url);
    });

    [RelayCommand]
    private void CopyPathWithLine()
    {
        if (ActiveDocument is not { } document)
        {
            Status = "Open a file to copy where it is";
            return;
        }
        var (first, last) = AgentPrompts.Lines(document.State.Content, document.SelectionStart, document.SelectionLength);
        if (document.SelectionLength == 0) (first, last) = AgentPrompts.Lines(document.State.Content, document.State.CaretOffset, 0);
        var place = RelativeToWorkspace(document.State.Path) + (first == last ? $":{first}" : $":{first}-{last}");
        if (TryCopy(place)) Status = $"Copied {place}";
    }

    [RelayCommand]
    private Task CopyQualifiedNameAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsCSharp: true, IsReadOnly: false } document)
        {
            Status = "Place the caret on a name in a C# file to copy it in full";
            return;
        }
        if (!_workspace.IsConnected)
        {
            Status = WhyNoWorker("Names are unavailable while the language worker is disconnected.");
            return;
        }
        await document.SyncAsync(_lifetime.Token);
        var state = document.State;
        var name = await _workspace.GetQualifiedNameAsync(new(state.Path, state.CaretOffset, state.Version), _lifetime.Token);
        if (name is null) Status = "Place the caret on a type or member to copy its name in full";
        else if (TryCopy(name)) Status = $"Copied {name}";
    });

    private async Task<(GitLineLink Link, GitFileBase File)?> WebLinkAsync()
    {
        if (ActiveDocument is not { } document)
        {
            Status = "Open a file to link to its lines";
            return null;
        }
        if (document.GitBase is not { } file)
        {
            Status = "This file is in no Git repository, so it has no web page";
            return null;
        }
        if (file.Remote is not { } remote)
        {
            Status = "This repository has no remote with a web page";
            return null;
        }
        if (!file.IsTracked || file.HeadCommit is not { } commit || file.HeadText is not { } committed)
        {
            Status = $"{Path.GetFileName(document.State.Path)} is in no commit yet, so it has no page on {remote.HostName}";
            return null;
        }
        var text = document.State.Content;
        int start = document.SelectionLength > 0 ? document.SelectionStart : document.State.CaretOffset;
        int length = document.SelectionLength;
        var link = await Task.Run(() =>
        {
            var (first, last) = AgentPrompts.Lines(text, start, length);
            return GitLineLink.Create(remote, commit, file.RelativePath, committed, text, first, last);
        });
        return (link, file);
    }

    private bool TryCopy(string text)
    {
        if (_clipboard.TrySetText(text)) return true;
        Status = "Another application is using the clipboard. Try again.";
        return false;
    }

    /// <summary>The path below the solution's folder. A file outside of it has none worth copying; its full path is.</summary>
    private string RelativeToWorkspace(string path)
    {
        var root = WorkspaceRoot;
        if (root.Length == 0) return path;
        var relative = Path.GetRelativePath(root, path);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative;
    }

    private IEnumerable<PaletteEntry> CopyReferenceCommands()
    {
        yield return Command("Edit", "Copy link to the selected lines", CopyWebLinkCommand, icon: "Link", detail: "Their page on GitHub, Azure DevOps, GitLab or Bitbucket, as of the last commit");
        yield return Command("Edit", "Open the selected lines in the browser", OpenWebLinkCommand, icon: "Link", detail: "On GitHub, Azure DevOps, GitLab or Bitbucket, as of the last commit");
        yield return Command("Edit", "Copy path with line", CopyPathWithLineCommand, icon: "Copy", detail: "Relative to the solution's folder, such as src\\App.xaml.cs:12");
        yield return Command("Edit", "Copy name in full", CopyQualifiedNameCommand, icon: "Copy", detail: "The type or member at the caret with its namespace");
    }
}
