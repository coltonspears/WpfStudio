using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.UiTestRecord;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;
using WpfStudio.Core.Testing;
using WpfStudio.Workspace;

namespace WpfStudio.App.ViewModels;

/// <summary>Between a type and the class with its tests, which are found by how they are named after each other.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>From a type to its tests and from a test class to what it tests. For a type without tests, a new class is offered.</summary>
    [RelayCommand]
    private Task GoToTestAsync() => GuardAsync(async () =>
    {
        if (ActiveDocument is not { IsCSharp: true } document)
        {
            Status = "Open a C# file to go between a type and its tests";
            return;
        }
        string text = document.State.Content;
        int caret = document.State.CaretOffset;
        if (await Task.Run(() => NavigationBar.Read(text, caret, _lifetime.Token)) is not ({ IsTopLevel: false } type, var member))
        {
            Status = "There is no type in this file";
            return;
        }
        // A type nested in another is tested with it.
        var name = NavigationBar.SimpleName(type.FullName.Split('.')[0]);
        if (TestClassNames.IsTestClass(name)) await GoToTestedTypeAsync(name);
        else if (!await GoToTestsOfAsync(name)) await OfferTestClassAsync(name, type.Namespace, MemberName(member), document.State.Path);
    });

    private async Task GoToTestedTypeAsync(string testClass)
    {
        var candidates = TestClassNames.Tested(testClass);
        var found = await DeclaredTypesAsync(candidates[^1], candidates.Contains);
        // The name with most of the test class's words is the likeliest.
        var closest = found.OrderByDescending(type => type.Name.Length).ToArray();
        if (closest is [])
        {
            Status = $"No type is named {candidates[0]}, as {testClass} suggests";
            return;
        }
        await ShowRelatedAsync([.. closest.Where(type => type.Name == closest[0].Name)], $"types named {closest[0].Name}");
    }

    private async Task<bool> GoToTestsOfAsync(string type)
    {
        var wanted = TestClassNames.TestsOf(type);
        var found = await DeclaredTypesAsync(type, wanted.IsMatch);
        if (found.Count == 0) return false;
        await ShowRelatedAsync([.. found.OrderBy(test => test.Name.Length)], $"places with tests of {type}");
        return true;
    }

    /// <summary>Goes to the first, and lists them all when there are several. Of the files a partial class is in, the one named after it is first.</summary>
    private async Task ShowRelatedAsync(IReadOnlyList<(string Name, NavigationResult Place)> found, string what)
    {
        var first = found.FirstOrDefault(type => type.Name == found[0].Name && Path.GetFileNameWithoutExtension(type.Place.Path).Equals(type.Name, StringComparison.OrdinalIgnoreCase));
        var place = first.Place ?? found[0].Place;
        await NavigateAsync(place.Path, place.Line, place.Column);
        if (found.Count == 1) return;
        ShowResults($"{found.Count} {what}", [.. found.Select(type => type.Place)], reveal: false);
        Status = $"{found.Count} {what}; the others are listed in Search.";
    }

    private async Task OfferTestClassAsync(string type, string? space, string? member, string file)
    {
        if (ProjectOf(file) is not { } tested)
        {
            Status = $"No class with tests of {type} was found";
            return;
        }
        var subject = new TestClassScaffold.Subject(type, space, member, file, tested);
        var tests = await ((IUiTestRecordHost)this).UiTestProjectsAsync(_lifetime.Token);
        if (TestClassScaffold.ProjectFor(subject.Project, tests, Projects) is not { } project)
        {
            Status = $"No class with tests of {subject.Type} was found, and no test project references {subject.Project.Name}";
            return;
        }
        var path = TestClassScaffold.PathFor(subject, project, Directory.Exists);
        if (_store.Find(path) is not null || File.Exists(path))
        {
            // It is there under the right name and declares something else, or nothing yet.
            await NavigateAsync(path, 1, 1);
            return;
        }
        var text = TestClassScaffold.Write(subject, project, path, await Task.Run(() => UsingsOf(project.ProjectPath)), Environment.NewLine);
        var edit = new WorkspaceEditResult([new DocumentEdits(path, 0, [new TextEdit(0, 0, text)], null, Create: true)], []);
        if (!await ReviewAndApplyAsync($"Create a class with tests of {subject.Type}", edit)) return;
        Status = $"{Path.GetFileName(path)} is new in {project.Name}. Save it to keep it.";
    }

    /// <summary>The project file and the files that global usings are kept in.</summary>
    private string UsingsOf(string projectPath)
    {
        var project = Projects.FirstOrDefault(candidate => string.Equals(candidate.ProjectPath, projectPath, StringComparison.OrdinalIgnoreCase));
        var files = (project?.Files ?? []).Select(file => file.Path).Where(path => Path.GetFileNameWithoutExtension(path).Contains("Usings", StringComparison.OrdinalIgnoreCase));
        var text = new StringBuilder();
        foreach (var file in files.Prepend(projectPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                text.AppendLine(SharedFile.ReadAllText(file));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A using too many is only a hint in the new file.
            }
        }
        return text.ToString();
    }

    private WorkspaceProject? ProjectOf(string path) =>
        Projects.FirstOrDefault(project => project.Files.Any(file => string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The member's name for a test: the caret in a constructor or an operator names none.</summary>
    private static string? MemberName(NavigationMember? member) => member is { Kind: "Method" or "Property" } && NavigationBar.SimpleName(member.Name) is var name && name.All(char.IsLetterOrDigit) ? name : null;
}
