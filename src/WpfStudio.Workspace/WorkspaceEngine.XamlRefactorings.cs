using Microsoft.CodeAnalysis;
using WpfStudio.Contracts;
using WpfStudio.Workspace.Xaml;
using Kinds = WpfStudio.Contracts.XamlRefactoringKinds;

namespace WpfStudio.Workspace;

/// <summary>XAML refactorings: the markup ones work in any XAML file; resources in other files, view-model members and d:DataContext need the owning project.</summary>
public sealed partial class WorkspaceEngine
{
    private sealed record XamlRefactoringScope(XamlRefactoringInput Input, Project? Project, Compilation? Compilation, XamlResourceContext? Resources);

    public async Task<IReadOnlyList<XamlRefactoringOffer>> GetXamlRefactoringsAsync(XamlRefactoringRequest request, CancellationToken cancellationToken)
    {
        var scope = await XamlRefactoringScopeAsync(request, cancellationToken).ConfigureAwait(false);
        var offers = new List<XamlRefactoringOffer>();
        if (scope.Compilation is { } compilation && _xamlLanguage.FindMissingMember(request.Document.Text, request.Document.Position, compilation, cancellationToken, scope.Resources) is { } missing
            && missing.Owner.DeclaringSyntaxReferences.Any(reference => reference.SyntaxTree.FilePath is { Length: > 0 } path && File.Exists(path)))
        {
            var owner = missing.Owner.Name;
            offers.Add(missing.TargetProperty == "Command"
                ? new(Kinds.CreateCommand, $"Create command '{missing.Name}' on {owner}")
                : new(Kinds.CreateProperty, $"Create property '{missing.Name}' on {owner}"));
        }
        offers.AddRange(XamlRefactorings.Offers(scope.Input, cancellationToken));
        offers.AddRange(RepeatedValueOffers(scope.Input, cancellationToken));
        if (scope.Compilation is not null && DesignDataContextOffer(request.Document, scope.Compilation, cancellationToken) is { } designData) offers.Add(designData);
        if (scope.Project is null) return offers;
        lock (_gate) return IsCurrentXamlProject(scope.Project) ? offers : [];
    }

    public async Task<XamlRefactoringResult> ApplyXamlRefactoringAsync(XamlRefactoringRequest request, CancellationToken cancellationToken)
    {
        var scope = await XamlRefactoringScopeAsync(request, cancellationToken).ConfigureAwait(false);
        XamlRefactoringResult result;
        if (request.Kind is Kinds.CreateProperty or Kinds.CreateCommand)
        {
            if (scope is not { Project: { } project, Compilation: { } compilation })
                return new(null, "The view model's types are unavailable. Open or reload the owning project and try again.");
            if (_xamlLanguage.FindMissingMember(request.Document.Text, request.Document.Position, compilation, cancellationToken, scope.Resources) is not { } missing)
                return new(null, "The binding no longer names a missing member. Press Ctrl+. again.");
            var proposal = await XamlBindingMemberGenerator.CreateAsync(project.Solution, compilation, missing, request.Kind == Kinds.CreateCommand, cancellationToken).ConfigureAwait(false);
            if (proposal is null)
                return new(null, $"{missing.Owner.Name} cannot take a generated member here: its source is generated, read-only, has errors, or already declares '{missing.Name}'.");
            lock (_gate)
            {
                if (!IsCurrentXamlProject(project)) return new(null, "Project types changed while the member was prepared. Try again.");
                long version = _documents.Version(proposal.Path);
                if (version > 0 && _documents.Text(proposal.Path) != proposal.OriginalText) return new(null, "The view model changed while the member was prepared. Try again.");
                var after = proposal.OriginalText.Remove(proposal.Edit.Start, proposal.Edit.Length).Insert(proposal.Edit.Start, proposal.Edit.NewText);
                var before = after.AsSpan(0, proposal.NameOffset);
                int line = before.Count('\n') + 1, column = proposal.NameOffset - before.LastIndexOf('\n');
                return new(new WorkspaceEditResult([new DocumentEdits(proposal.Path, version, [proposal.Edit], TextHash(proposal.OriginalText))],
                    proposal.Warning is null ? [] : [proposal.Warning]), null, new SourceLocation(proposal.Path, proposal.NameOffset, missing.Name.Length, line, column, proposal.Description));
            }
        }
        result = request.Kind.StartsWith(XamlRepeatedValueKinds.UseResourcePrefix, StringComparison.Ordinal)
            ? XamlRefactorings.ApplyUseResource(scope.Input, request.Kind, cancellationToken)
            : XamlRefactorings.Apply(scope.Input, request.Kind, request.Choices, cancellationToken);
        if (scope.Project is null) return result;
        lock (_gate) return IsCurrentXamlProject(scope.Project) ? result : new(null, "Project types changed while the refactoring was prepared. Try again.");
    }

    /// <summary>The document with what the project knows about it: its types, App.xaml, and the dictionaries this file and App.xaml merge.</summary>
    private async Task<XamlRefactoringScope> XamlRefactoringScopeAsync(XamlRefactoringRequest request, CancellationToken token)
    {
        var document = request.Document;
        await EnsurePageProjectionAsync(token).ConfigureAwait(false);
        ValidatePosition(document.Position, document.Text.Length);
        int start = Math.Clamp(request.SelectionStart, 0, document.Text.Length), length = Math.Clamp(request.SelectionLength, 0, document.Text.Length - start);
        var bare = new XamlRefactoringInput(Path.GetFullPath(document.Path), document.Text, document.Version, document.Position, start, length);
        var (project, _) = GetXamlProject(document.Path, document.ProjectPath);
        if (project is null || await project.GetCompilationAsync(token).ConfigureAwait(false) is not { } compilation) return new(bare, null, null, null);
        XamlResourceContext resources;
        try
        {
            var snapshot = await CaptureXamlResourcesAsync(project.Solution, [project.Id], document.XamlOverlays, token, document.Path, document.Text, document.Version).ConfigureAwait(false);
            resources = snapshot.Context(project, document.Path);
        }
        catch (InvalidOperationException)
        {
            return new(bare with { Compilation = compilation }, project, compilation, null);
        }
        return new(bare with { Files = ResourceFiles(resources, document, compilation, token), Compilation = compilation }, project, compilation, resources);
    }

    /// <summary>App.xaml and the dictionaries merged into it or into this file, as far as their text was captured.</summary>
    private static IReadOnlyList<XamlResourceFile> ResourceFiles(XamlResourceContext context, XamlCompletionRequest request, Compilation compilation, CancellationToken token)
    {
        var files = new List<XamlResourceFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(request.Path) };
        void Merged(XamlResourceDocument origin, string text, bool here)
        {
            var schema = new XamlResourceSchema(compilation, token);
            foreach (var element in XamlSyntax.Read(text, token))
            {
                if (XamlSchemaService.IgnoredElement(element) || !schema.IsElement(element, "ResourceDictionary", origin.AssemblyName) || element.Attribute("Source") is not { } source) continue;
                if (context.Index.ResolveSource(origin, source.Value.Text, context.SourceAssembly, token).Document is not { } resolved) continue;
                if (context.Captured(resolved) is not { Text: { } captured } document || !File.Exists(document.Path) || !seen.Add(Path.GetFullPath(document.Path))) continue;
                files.Add(new(Path.GetFullPath(document.Path), captured, document.Version ?? 0,
                    $"{document.ResourcePath.Replace('\\', '/')} (merged into {(here ? "this file" : "the application")})", false, here ? element.Start : null, element.Start));
            }
        }
        if (context.Index.FindDocument(request.Path, context.SourceAssembly).Document is { } self) Merged(self, request.Text, true);
        if (context.ApplicationPath is { } application && context.Index.FindDocument(application, context.SourceAssembly, "ApplicationDefinition").Document is { } app
            && context.Captured(app) is { Text: { } appText } captured && File.Exists(captured.Path))
        {
            if (seen.Add(Path.GetFullPath(captured.Path))) files.Insert(0, new(Path.GetFullPath(captured.Path), appText, captured.Version ?? 0, Path.GetFileName(captured.Path), true));
            Merged(app, appText, false);
        }
        return files;
    }

    /// <summary>
    /// "Add d:DataContext" for a view without one, when a view model of the conventional name exists: OrderView or Order for
    /// OrderViewModel, MainWindow for MainWindowViewModel or MainViewModel. The shell writes it with the designer's own edit.
    /// </summary>
    private static XamlRefactoringOffer? DesignDataContextOffer(XamlCompletionRequest request, Compilation compilation, CancellationToken token)
    {
        if (!XamlInspections.IsWellFormed(request.Text, token)) return null;
        var root = XamlSyntax.Read(request.Text, token).FirstOrDefault();
        if (root is null || root.Parent is not null || root.Attribute(XamlSyntax.Language, "Class") is null) return null;
        if (root.Attribute("DataContext") is not null || root.Attribute(XamlSyntax.Design, "DataContext") is not null
            || root.Children.Any(child => child.LocalName.EndsWith(".DataContext", StringComparison.Ordinal))) return null;
        // Only the root's own tag: the offer belongs to the view, not to every element in it.
        if (request.Position < root.Start || request.Position > root.StartTagEnd) return null;
        var name = Path.GetFileNameWithoutExtension(request.Path);
        var stem = name;
        foreach (var suffix in new[] { "UserControl", "Window", "View", "Page", "Control", "Dialog" })
            if (stem.EndsWith(suffix, StringComparison.Ordinal) && stem.Length > suffix.Length)
            {
                stem = stem[..^suffix.Length];
                break;
            }
        foreach (var candidate in new[] { name + "Model", name + "ViewModel", stem + "ViewModel" }.Distinct())
        {
            var types = compilation.GetSymbolsWithName(candidate, SymbolFilter.Type, token).OfType<INamedTypeSymbol>()
                .Where(type => type.TypeKind == TypeKind.Class && type.ContainingType is null && !type.IsGenericType).Take(2).ToArray();
            if (types.Length != 1) continue;
            var type = types[0];
            return new(Kinds.AddDesignDataContext, $"Add d:DataContext for {type.Name}",
                new XamlRefactoringForm(TypeName: type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted))));
        }
        return null;
    }
}
