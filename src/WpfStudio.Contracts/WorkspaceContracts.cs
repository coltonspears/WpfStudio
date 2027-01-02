namespace WpfStudio.Contracts;

/// <summary>
/// <paramref name="UseCache"/> starts from the project model saved by the last full load; call RefreshAsync afterwards.
/// <paramref name="Projects"/> are the project files of a solution to load, each with the projects it references; the rest of the
/// solution is neither evaluated nor opened. Null loads everything <paramref name="Path"/> names, which for a solution filter
/// (.slnf) is what the filter lists.
/// </summary>
public sealed record LoadWorkspaceRequest(string Path, string Configuration = "Debug", string? TargetFramework = null, bool UseCache = false,
    IReadOnlyList<string>? Projects = null);
/// <summary>
/// <paramref name="SolutionPath"/> is the solution file behind <paramref name="Path"/>: that file itself, or the solution a solution
/// filter points at; null for a project opened on its own. <paramref name="SolutionProjects"/> are all the project files that solution
/// lists, loaded or not, so that the ones left out can still be shown and loaded. <paramref name="Cached"/> is true for a model saved by
/// an earlier load; MSBuild then has to refresh it, unless <paramref name="Verified"/> says that nothing it was made from has changed.
/// <paramref name="SolutionFolders"/> gives the solution folder of each of those projects that is in one, by project path, with the
/// folders around it before it: <c>src/Tools</c>.
/// </summary>
public sealed record WorkspaceSnapshot(string Path, string SdkVersion, IReadOnlyList<WorkspaceProject> Projects, IReadOnlyList<WorkspaceIssue> Issues, IReadOnlyList<string>? Configurations = null, bool Cached = false,
    string? SolutionPath = null, IReadOnlyList<string>? SolutionProjects = null, bool Verified = false, IReadOnlyDictionary<string, string>? SolutionFolders = null);
/// <summary>
/// <paramref name="IsSdkStyle"/> is false for a legacy project file, which only Visual Studio's MSBuild builds completely.
/// <paramref name="TargetFrameworkMoniker"/> is the evaluated framework identity, such as <c>.NETFramework,Version=v4.8</c>;
/// it is null for a multi-target project evaluated without a selected framework.
/// </summary>
public sealed record WorkspaceProject(string Id, string Name, string ProjectPath, string? TargetFramework, string? OutputPath, bool IsExecutable, IReadOnlyList<WorkspaceFile> Files, string? AssemblyName = null, string? ProjectAssetsPath = null,
    bool IsSdkStyle = true, string? TargetFrameworkMoniker = null, IReadOnlyList<ProjectDependency>? Dependencies = null);
/// <summary>A project's reference. Kind is Framework, Package, Project or Assembly; Path is the referenced project or assembly file when known.</summary>
public sealed record ProjectDependency(string Kind, string Name, string? Version = null, string? Path = null);
public sealed record WorkspaceFile(string Path, string Name, string Kind, bool IsGenerated = false, string? DocumentId = null, string? LogicalPath = null);
public sealed record WorkspaceIssue(string Message, string Severity = "Warning");
public sealed record UpdateDocumentRequest(string Path, string Text, long Version, bool Analyze = true);
/// <summary>
/// <paramref name="DeclarationsChanged"/> is false when the edit only touched method bodies, comments and the like, or in a page
/// nothing its code can see: nothing outside the file depends on it. <paramref name="TextChanged"/> is false when the worker had
/// this very text already, as when an unchanged file is opened.
/// </summary>
public sealed record DocumentUpdateResult(bool Accepted, long Version, IReadOnlyList<WorkspaceDiagnostic> Diagnostics, bool DeclarationsChanged = true, bool TextChanged = true);
// XAML remains a source buffer, not a C# Roslyn document. These requests keep the
// language engine independent of its editor and transport.
public sealed record XamlDocumentRequest(string Path, string Text, long Version, string? ProjectPath = null,
    IReadOnlyList<XamlDocumentOverlay>? XamlOverlays = null);
public sealed record XamlCompletionRequest(string Path, string Text, int Position, long Version, string? ProjectPath = null,
    IReadOnlyList<XamlDocumentOverlay>? XamlOverlays = null);
public sealed record XamlAnalysisResult(long Version, bool Accepted, IReadOnlyList<WorkspaceDiagnostic> Diagnostics, string? Status = null);
public sealed record XamlCompletionResult(bool Available, CompletionResult? Completion, string? Status = null);
public sealed record XamlHoverInfo(int Start, int Length, string Text);
/// <summary>A run of Quick Info text; <paramref name="Tag"/> is Roslyn's text tag (Keyword, Class, Method, Punctuation, LineBreak…).</summary>
public sealed record QuickInfoRun(string Tag, string Text);
/// <summary><paramref name="Kind"/> is Roslyn's section kind: Description, DocumentationComments, ReturnsDocumentationComments, Usage…</summary>
public sealed record QuickInfoSection(string Kind, IReadOnlyList<QuickInfoRun> Runs);
/// <summary>What hovering a C# symbol shows: its signature, documentation and related notes. <paramref name="Tags"/> name its kind and accessibility.</summary>
public sealed record QuickInfoResult(long Version, int Start, int Length, IReadOnlyList<string> Tags, IReadOnlyList<QuickInfoSection> Sections);
/// <summary>One place where a symbol is named. <paramref name="IsWrite"/> is true where it is given a value or declared with one.</summary>
public sealed record SymbolUse(int Start, int Length, bool IsWrite);
/// <summary>Where the symbol at a position is named in its own file, in the order of the text; its declaration is among them.</summary>
public sealed record SymbolUsesResult(long Version, IReadOnlyList<SymbolUse> Uses);
public sealed record XamlCodeAction(string Title, DocumentEdits Edit, IReadOnlyList<DocumentEdits>? AdditionalEdits = null);
/// <summary>
/// Where a XAML refactoring is asked for: the document, the caret in <see cref="XamlCompletionRequest.Position"/>, and the selection.
/// <paramref name="Kind"/> and <paramref name="Choices"/> are set when the refactoring is computed, from the offer and its form.
/// </summary>
public sealed record XamlRefactoringRequest(XamlCompletionRequest Document, int SelectionStart = 0, int SelectionLength = 0, string Kind = "",
    XamlRefactoringChoices? Choices = null);
/// <summary>
/// A XAML refactoring that applies at the caret. <paramref name="Kind"/> names it (see <c>XamlRefactoringKinds</c>); <paramref name="Form"/>
/// holds what its form needs and is null for one that needs no choices.
/// </summary>
public sealed record XamlRefactoringOffer(string Kind, string Title, XamlRefactoringForm? Form = null);
/// <summary>
/// What a refactoring's form offers. <paramref name="Targets"/> are the dictionaries a resource or style can go to; <paramref name="Setters"/>
/// the attributes a style can take; <paramref name="Siblings"/> each same-type sibling's attributes, written <c>Name=Value</c>;
/// <paramref name="Choices"/> the values a dropdown offers, such as the containers to wrap in; <paramref name="BasedOn"/> the element's own
/// Style, which a new style is based on; <paramref name="TypeName"/> the view model a d:DataContext names.
/// </summary>
public sealed record XamlRefactoringForm(string? SuggestedKey = null, IReadOnlyList<XamlResourceTarget>? Targets = null,
    IReadOnlyList<XamlStyleSetterChoice>? Setters = null, string? TargetType = null, IReadOnlyList<IReadOnlyList<string>>? Siblings = null,
    IReadOnlyList<string>? Choices = null, string? Mode = null, string? UpdateSourceTrigger = null, string? FallbackValue = null,
    string? TypeName = null, string? AssemblyName = null, string? BasedOn = null);
/// <summary>
/// A dictionary a resource can be written to. <paramref name="Keys"/> are the keys it already holds (an implicit style as
/// <c>{x:Type Name}</c>); <paramref name="OtherUses"/> how many other identical values in this file it can replace; when
/// <paramref name="DynamicOnlyReason"/> is set, a StaticResource would be read before the resource exists.
/// </summary>
public sealed record XamlResourceTarget(string Id, string Label, IReadOnlyList<string> Keys, int OtherUses = 0, string? DynamicOnlyReason = null);
/// <summary>An attribute a style can take as a setter, ticked or not to start with; <paramref name="Reason"/> says why it starts unticked.</summary>
public sealed record XamlStyleSetterChoice(string Property, string Value, bool Selected, string? Reason = null);
/// <summary>What the user chose in a refactoring's form. Unused fields stay at their defaults.</summary>
public sealed record XamlRefactoringChoices(string? Key = null, string? Target = null, bool Dynamic = false, bool ReplaceAll = false,
    IReadOnlyList<string>? Properties = null, bool ApplyToSiblings = false, string? Container = null, string? Mode = null,
    string? UpdateSourceTrigger = null, string? FallbackValue = null);
/// <summary>
/// The edits of a computed refactoring for the change review, or <paramref name="Error"/> saying why there are none.
/// <paramref name="Open"/> is where to go afterwards, such as a generated member.
/// </summary>
public sealed record XamlRefactoringResult(WorkspaceEditResult? Edit, string? Error = null, SourceLocation? Open = null);
/// <summary>The names of the XAML refactorings, as <see cref="XamlRefactoringOffer.Kind"/> and <see cref="XamlRefactoringRequest.Kind"/> carry them.</summary>
public static class XamlRefactoringKinds
{
    public const string ExtractResource = "ExtractResource", ExtractStyle = "ExtractStyle", Wrap = "Wrap", RemoveWrapper = "RemoveWrapper",
        CreateProperty = "CreateProperty", CreateCommand = "CreateCommand", ToPropertyElement = "ToPropertyElement", ToAttribute = "ToAttribute",
        StackPanelToGrid = "StackPanelToGrid", GridToStackPanel = "GridToStackPanel", ExpandElement = "ExpandElement", CollapseElement = "CollapseElement",
        AddDesignDataContext = "AddDesignDataContext", BindingOptions = "BindingOptions";
}
public sealed record DocumentPositionRequest(string Path, int Position, long Version);
public sealed record DocumentRequest(string Path, long Version);
/// <summary>Formats the part of one synchronized C# document that <paramref name="Range"/> covers.</summary>
public sealed record FormatRangeRequest(string Path, long Version, SourceRange Range);
public sealed record WorkspaceDiagnostic(string Id, string Message, string Severity, string? Path, int Line, int Column, int Start, int Length,
    string? ProjectPath = null, string? ProjectName = null, string? HelpLink = null);
/// <summary>
/// The compiler errors of every project an edit can have broken, whether or not the files they are in are open. <paramref name="Total"/>
/// is how many there are when <paramref name="Errors"/> was cut short, and <paramref name="PendingProjects"/> how many projects are still to be checked.
/// </summary>
public sealed record ProjectErrorsResult(IReadOnlyList<WorkspaceDiagnostic> Errors, int Total, int PendingProjects);
public sealed record WorkspaceDiagnosticEvent(string Path, long Version, IReadOnlyList<WorkspaceDiagnostic> Diagnostics);
/// <summary><paramref name="Origin"/> says where the entry comes from: its namespace, or the type a member belongs to.</summary>
public sealed record CompletionEntry(string Id, string DisplayText, string InsertText, string? Description, IReadOnlyList<string> Tags, bool Recommended = false, string? Origin = null);
/// <summary><paramref name="Incomplete"/> means more entries matched than were sent, so the list must be asked for again as more is typed.</summary>
public sealed record CompletionResult(long Version, int Start, int Length, IReadOnlyList<CompletionEntry> Items, bool Incomplete = false, PostfixTemplates? Postfix = null);
/// <summary>A question about the syntax of C# text as it is in the editor. It needs no synchronized buffer, nor a file that belongs to a project.</summary>
public sealed record SyntaxRequest(string Path, string Text, int Start = 0, int Length = 0);
/// <summary>Which of the namespaces the code at a position cannot use yet. The text is the file's as it is in the editor.</summary>
public sealed record MissingUsingsRequest(string Path, string Text, int Position, IReadOnlyList<string> Namespaces);
public sealed record SourceRange(int Start, int Length);
/// <summary>
/// A declaration in one file: <paramref name="Name"/> with its parameters, <paramref name="Type"/> what it returns or holds. <paramref name="Start"/>
/// and <paramref name="End"/> are the whole declaration; line and column are those of its name. <paramref name="Namespace"/> is the
/// namespace it is declared in, which tells apart two types of one name in one file.
/// </summary>
public sealed record OutlineEntry(string Name, string Kind, string? Type, string? Container, int Start, int End, int Line, int Column, string? Namespace = null);
/// <summary>What can be made of the expression before the dot. Accepting one replaces everything from <paramref name="Start"/>, where that expression begins, up to the caret.</summary>
public sealed record PostfixTemplates(int Start, IReadOnlyList<PostfixTemplate> Items);
/// <summary><paramref name="Body"/> is a snippet body with the expression already in it; <paramref name="Example"/> says what it makes.</summary>
public sealed record PostfixTemplate(string Name, string Example, string Body);
public sealed record CompletionEditRequest(string Path, long Version, string ItemId);
public sealed record TextEdit(int Start, int Length, string NewText);
/// <summary>Edits to one file. <paramref name="Create"/> marks a new file whose edits insert its whole text.</summary>
public sealed record DocumentEdits(string Path, long Version, IReadOnlyList<TextEdit> Edits, string? ExpectedTextHash = null, bool Create = false);
/// <summary><paramref name="Display"/> is the parameter as its signature writes it, with modifiers and a default value.</summary>
public sealed record SignatureParameter(string Name, string Type, string? Documentation, string? Display = null);
/// <summary>
/// <paramref name="Prefix"/> is the signature up to its parameter list, such as <c>void Console.WriteLine</c>. With a
/// <paramref name="Suffix"/>, which is what follows the parameters, both hold the brackets as well.
/// </summary>
public sealed record SignatureEntry(string Label, string? Documentation, IReadOnlyList<SignatureParameter> Parameters, string? Prefix = null, string? Suffix = null);
/// <summary>
/// The overloads of the call the position is in. <paramref name="ActiveParameter"/> is the argument being typed,
/// <paramref name="ActiveSignature"/> the overload that argument list fits best, and <paramref name="Start"/> the offset
/// just inside the call's opening bracket, or -1 when the position is in no call. An argument written with its
/// parameter's name, as in <c>M(second: 1, first: 2)</c>, goes to that parameter wherever it stands in the call:
/// <paramref name="ActiveName"/> is then that name, and null for an argument given by position.
/// </summary>
public sealed record SignatureHelpResult(long Version, int ActiveParameter, IReadOnlyList<SignatureEntry> Signatures, int ActiveSignature = 0, int Start = -1, string? ActiveName = null);
/// <summary>
/// Where a symbol is declared. With no locations, <paramref name="Status"/> says why; with some, it may say they are a best
/// guess. <paramref name="Resolved"/> is false when the name at the position did not resolve to a symbol at all.
/// </summary>
public sealed record DefinitionResult(IReadOnlyList<SourceLocation> Locations, string? Status = null, bool Resolved = true);
/// <summary>
/// A member of a type that the type's own file does not declare: one in another part of a partial type, or one inherited from a base
/// type with source. <paramref name="Origin"/> says which, such as <c>MainViewModel.Commands.cs</c> or <c>ViewModelBase</c>.
/// </summary>
public sealed record TypeMemberEntry(string Name, string Kind, string? Type, string Origin, bool Inherited, SourceLocation Location);
public sealed record TypeMembersResult(long Version, IReadOnlyList<TypeMemberEntry> Members);
public sealed record SymbolReferenceRequest(string Path, int Position, long Version, string? Text = null,
    string? ProjectPath = null, IReadOnlyList<XamlDocumentOverlay>? XamlOverlays = null);
public sealed record SymbolReferenceResult(IReadOnlyList<SourceLocation> Locations, IReadOnlyList<string> Warnings, bool SymbolFound = true);
public sealed record RenameRequest(string Path, int Position, long Version, string NewName, string? Text = null,
    string? ProjectPath = null, IReadOnlyList<XamlDocumentOverlay>? XamlOverlays = null);
public sealed record RefactorRequest(string Path, int Position, long Version, string Action);
/// <summary>A solution-wide type and member search. The query may be qualified, for example <c>Customer.Save</c>.</summary>
public sealed record SymbolSearchRequest(string Query, int Limit = 100);
public sealed record SymbolSearchResult(string Name, string Kind, string? Container, SourceLocation Location);
/// <summary>Code fixes and refactorings for a caret (<paramref name="Length"/> 0) or selection.</summary>
public sealed record CodeActionsRequest(string Path, int Start, int Length, long Version);
/// <summary>An offered action. <paramref name="Kind"/> is "Fix" or "Refactor"; the identifier is valid until the document changes.</summary>
public sealed record CodeActionEntry(string Id, string Title, string Kind);
public sealed record CodeActionsResult(long Version, IReadOnlyList<CodeActionEntry> Actions);
public sealed record ApplyCodeActionRequest(string Path, long Version, string Id);
/// <summary>A semantically classified range. Kind is Type, Interface, Enum, TypeParameter, Method, Property, Field, Event, Constant, EnumMember, Parameter, Local or Namespace.</summary>
public sealed record SemanticSpan(int Start, int Length, string Kind);
/// <summary>Text shown inline before <paramref name="Position"/> without being part of the document. Kind is Parameter or Type.</summary>
public sealed record InlayHint(int Position, string Text, string Kind);
/// <summary>
/// Reference counts above a declaration. <paramref name="XamlReferences"/> counts verified XAML uses (bindings,
/// event handlers); <paramref name="XamlName"/> names the generated member XAML uses, such as SaveCommand.
/// <paramref name="StartLine"/> and <paramref name="EndLine"/> span the whole declaration, attributes included.
/// <paramref name="Counted"/> is false when the time for counting ran out first, and the counts then say nothing.
/// </summary>
public sealed record CodeLensEntry(int Line, int Position, string Name, int References, int XamlReferences, string? XamlName = null, int StartLine = 0, int EndLine = 0, TestLens? Test = null, bool Counted = true);
/// <summary>Set for a test, and without <paramref name="Method"/> for a class with tests. The class is named as in <see cref="TestMethodEntry"/>.</summary>
public sealed record TestLens(string ClassName, string? Method);
/// <summary><paramref name="Counted"/> is how many declarations were searched for this answer; the rest kept counts no edit could have changed.</summary>
public sealed record CodeLensResult(long Version, IReadOnlyList<CodeLensEntry> Entries, bool Complete, string? Status = null, int Counted = 0)
{
    /// <summary>Declarations after this many in a file get no lens.</summary>
    public const int MaximumDeclarations = 300;
}
/// <summary>
/// A test method of the loaded solution. <paramref name="ClassName"/> is written as test adapters write it, with nested types after a plus,
/// and is the class the test runs as, which for an inherited test is not the one the place shows. The declaration begins with its attributes.
/// <paramref name="Traits"/> are those of the method and of the class it runs as.
/// </summary>
public sealed record TestMethodEntry(string ProjectPath, string ClassName, string Method, string Path, int Line, int Column, int StartLine, int EndLine, IReadOnlyList<TestTrait>? Traits = null);
public sealed record EditorDecorationsResult(long Version, IReadOnlyList<SemanticSpan> Spans, IReadOnlyList<InlayHint> Hints);
/// <summary>
/// <paramref name="ApiChanges"/> are the declarations other projects can use that the edit renames, removes or changes, by project:
/// uses of them in projects that are not loaded are not edited with it.
/// </summary>
public sealed record WorkspaceEditResult(IReadOnlyList<DocumentEdits> Documents, IReadOnlyList<string> Warnings,
    XamlNameProjectionPlan? NameProjection = null, IReadOnlyList<ApiChange>? ApiChanges = null);
/// <summary>Declarations of <paramref name="ProjectPath"/> that other projects can use and that an edit renames, removes or changes, as C# shows them.</summary>
public sealed record ApiChange(string ProjectPath, IReadOnlyList<string> Symbols);

/// <summary>All offsets are zero-based UTF-16; source lines and columns are one-based.</summary>
public interface IWorkspaceRpc
{
    /// <summary>An operation refreshed closed source files internally; cached semantic results are stale.</summary>
    event EventHandler? SemanticStateChanged;
    /// <summary>A whole-project compilation contradicted an analysis reply. Nothing semantic changed: only diagnostics need requesting again.</summary>
    event EventHandler? ProjectDiagnosticsChanged;
    /// <summary>What <see cref="GetProjectErrorsAsync"/> answers has changed.</summary>
    event EventHandler? ProjectErrorsChanged;
    Task<WorkspaceSnapshot> LoadAsync(LoadWorkspaceRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// Gives every C# project the analyzers of extensions, now and after each load to come.
    /// </summary>
    Task SetExtensionAnalyzersAsync(ExtensionAnalyzersRequest request, CancellationToken cancellationToken = default) => Task.CompletedTask;
    /// <summary>Which of a loaded project's references its code and XAML use, per compilation; compiles the project, so ask on demand only.</summary>
    Task<ProjectDependencyUseResult> GetProjectDependencyUseAsync(ProjectDependencyUseRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new ProjectDependencyUseResult([], "This language worker cannot tell which references are used. Restart the workspace."));
    /// <summary>Loads with MSBuild while the current solution keeps serving requests. Fails without changing anything.</summary>
    Task<bool> PrepareRefreshAsync(LoadWorkspaceRequest request, CancellationToken cancellationToken);
    /// <summary>Replaces the current solution with the prepared one; open buffers must be replayed afterwards.</summary>
    Task<WorkspaceSnapshot> CommitRefreshAsync(LoadWorkspaceRequest request, CancellationToken cancellationToken);
    Task<DocumentUpdateResult> UpdateDocumentAsync(UpdateDocumentRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// The diagnostics of a C# buffer the worker holds in this version. It is not accepted when the buffer has another version by now
    /// or was closed. Unlike an update it changes nothing, so it need not wait its turn behind edits and can be asked again.
    /// </summary>
    Task<DocumentUpdateResult> AnalyzeDocumentAsync(DocumentRequest request, CancellationToken cancellationToken);
    Task<XamlNameProjectionResult> ApplyXamlNameProjectionAsync(XamlNameProjectionRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new XamlNameProjectionResult(false, "This language worker does not support live XAML name projection."));
    Task<XamlAnalysisResult> AnalyzeXamlAsync(XamlDocumentRequest request, CancellationToken cancellationToken);
    /// <summary>Whether the type at the caret can move to its own file, and whether the file can be renamed after its type. Reads syntax only.</summary>
    Task<TypeFileOffer> GetTypeFileOfferAsync(TypeFileRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new TypeFileOffer(request.Version, MoveProblem: TypeFileMessages.Unsupported, RenameProblem: TypeFileMessages.Unsupported));
    /// <summary>Computes, but does not apply, moving the type at the caret to a file of its own beside this one.</summary>
    Task<TypeFileEditResult> MoveTypeToFileAsync(TypeFileRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new TypeFileEditResult(null, TypeFileMessages.Unsupported));
    /// <summary>Computes renaming the file after the one type it declares; the rename happens once the review is accepted.</summary>
    Task<TypeFileEditResult> RenameFileToTypeAsync(TypeFileRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new TypeFileEditResult(null, TypeFileMessages.Unsupported));
    /// <summary>Computes, but does not apply, making each file's namespace match its folder, with every C# and XAML use of the moved types.</summary>
    Task<TypeFileEditResult> SyncNamespacesAsync(TypeFileSyncRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new TypeFileEditResult(null, TypeFileMessages.Unsupported));
    Task<XamlProjectAnalysisResult> AnalyzeXamlProjectAsync(XamlProjectAnalysisRequest request, CancellationToken cancellationToken);
    /// <summary>Finds unused resources, names and aliases, and StaticResource uses that fail at run time, across the solution.</summary>
    Task<XamlCleanupResult> AnalyzeXamlCleanupAsync(XamlCleanupRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new XamlCleanupResult(request.Generation, false, [], 0, 0, 0, Status: "This language worker does not support XAML cleanup analysis."));
    /// <summary>Finds literal values the solution's XAML repeats, and those equal to a resource the places can already reach.</summary>
    Task<XamlRepeatedValuesResult> FindXamlRepeatedValuesAsync(XamlRepeatedValuesRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new XamlRepeatedValuesResult(request.Generation, false, [], 0, 0, 0, Status: "This language worker cannot look for repeated XAML values. Restart the workspace."));
    /// <summary>Computes the edit that turns chosen repeated values into resource references. It changes no file.</summary>
    Task<XamlRefactoringResult> EditXamlRepeatedValuesAsync(XamlRepeatedValueEditRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new XamlRefactoringResult(null, "This language worker cannot change repeated XAML values. Restart the workspace."));
    Task<RefreshDiskDocumentsResult> RefreshDiskDocumentsAsync(RefreshDiskDocumentsRequest request, CancellationToken cancellationToken);
    Task<XamlCompletionResult> GetXamlCompletionsAsync(XamlCompletionRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<SourceLocation>> GetXamlDefinitionAsync(XamlCompletionRequest request, CancellationToken cancellationToken);
    /// <summary>The solution's dependency-injection registrations, what asks for each service, and missing, captive and circular dependencies.</summary>
    Task<DiRegistrationReport> FindDiRegistrationsAsync(DiRegistrationRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new DiRegistrationReport(false, [], [], [], [], [], Status: "This language worker cannot list service registrations. Restart the language service."));
    Task<XamlHoverInfo?> GetXamlHoverAsync(XamlCompletionRequest request, CancellationToken cancellationToken);
    /// <summary>What extracting the element at the caret into a UserControl would do, and what stops or endangers it. It changes no file.</summary>
    Task<XamlExtractPlan> PlanXamlExtractAsync(XamlExtractRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new XamlExtractPlan("This language worker cannot extract XAML. Restart the language service."));
    /// <summary>Computes the new control's files and the edit to the view for the change review. It changes no file.</summary>
    Task<XamlRefactoringResult> ExtractXamlAsync(XamlExtractRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new XamlRefactoringResult(null, "This language worker cannot extract XAML. Restart the language service."));
    Task<IReadOnlyList<XamlCodeAction>> GetXamlCodeActionsAsync(XamlCompletionRequest request, CancellationToken cancellationToken);
    /// <summary>The XAML refactorings that apply at the caret or selection: extract to resource or style, wrap, convert and the like.</summary>
    Task<IReadOnlyList<XamlRefactoringOffer>> GetXamlRefactoringsAsync(XamlRefactoringRequest request, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<XamlRefactoringOffer>>([]);
    /// <summary>Computes the refactoring named by the request's kind with the user's choices. It changes no file.</summary>
    Task<XamlRefactoringResult> ApplyXamlRefactoringAsync(XamlRefactoringRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new XamlRefactoringResult(null, "This language worker cannot refactor XAML. Restart the workspace."));
    /// <summary>Goes back to the file as it is saved, and says whether that changed anything for other files.</summary>
    Task<bool> CloseDocumentAsync(string path, CancellationToken cancellationToken);
    /// <summary>Finds types and members nothing in the solution's C# or XAML uses. Changes nothing.</summary>
    Task<UnusedCodeReport> FindUnusedCodeAsync(UnusedCodeRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new UnusedCodeReport(false, [], 0, 0, 0, [], Status: "This language worker cannot find unused code. Restart the language service."));
    /// <summary>Computes, but does not apply, the removal of declarations Find unused code reported.</summary>
    Task<WorkspaceEditResult> RemoveUnusedCodeAsync(UnusedCodeRemovalRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new WorkspaceEditResult([], ["This language worker cannot remove unused code. Restart the language service."]));
    Task<CompletionResult> GetCompletionsAsync(DocumentPositionRequest request, CancellationToken cancellationToken);
    Task<TextEdit?> GetCompletionEditAsync(CompletionEditRequest request, CancellationToken cancellationToken);
    /// <summary>Finds C# code by its syntax, with placeholders; or, with <c>AnalyzeOnly</c>, reads the pattern and replacement only.</summary>
    Task<StructuralSearchResult> FindStructuralAsync(StructuralSearchRequest request, CancellationToken cancellationToken)
        => Task.FromResult(StructuralSearchResult.Unavailable(request.Generation, "This language service cannot search by structure. Restart the language service."));
    /// <summary>Computes, but does not apply, the rewrite of a structural search's matches; every file is searched again first.</summary>
    Task<StructuralSearchReplaceResult> ReplaceStructuralAsync(StructuralSearchReplaceRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new StructuralSearchReplaceResult(null, 0, Error: "This language service cannot replace by structure. Restart the language service."));
    Task<QuickInfoResult?> GetCompletionDetailsAsync(CompletionEditRequest request, CancellationToken cancellationToken);
    Task<SignatureHelpResult> GetSignatureHelpAsync(DocumentPositionRequest request, CancellationToken cancellationToken);
    Task<QuickInfoResult?> GetQuickInfoAsync(DocumentPositionRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// The uses of the symbol at a position in that file alone, quick enough to follow the caret, or the keywords that belong together
    /// with the one there. Null where there is neither.
    /// </summary>
    Task<SymbolUsesResult?> GetSymbolUsesAsync(DocumentPositionRequest request, CancellationToken cancellationToken) => Task.FromResult<SymbolUsesResult?>(null);
    /// <summary>The edits that format the statement or block which a ';' or '}' typed right before the position has completed; none after it.</summary>
    Task<IReadOnlyList<TextEdit>> FormatTypedAsync(DocumentPositionRequest request, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TextEdit>>([]);
    /// <summary>The name of the symbol at a position with its namespace and type, as <c>System.Linq.Enumerable.Where</c>; null where none is named.</summary>
    Task<string?> GetQualifiedNameAsync(DocumentPositionRequest request, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    Task<IReadOnlyList<SourceLocation>> GetDefinitionAsync(DocumentPositionRequest request, CancellationToken cancellationToken);
    /// <summary>As <see cref="GetDefinitionAsync"/>, and says why when there is nowhere to go.</summary>
    Task<DefinitionResult> FindDefinitionAsync(DocumentPositionRequest request, CancellationToken cancellationToken);
    /// <summary>Go to definition for a symbol declared in an assembly: its type decompiled into a cached read-only file. Cancellable.</summary>
    Task<DecompiledSourceResult> GetDecompiledSourceAsync(DecompiledSourceRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new DecompiledSourceResult([], "This language worker cannot decompile. Restart the language service."));
    /// <summary>The IL of the member at a position, in a read-only file: the project compiled as it stands in the editors, or the assembly a decompiled file is from.</summary>
    Task<IntermediateLanguageResult> GetIntermediateLanguageAsync(IntermediateLanguageRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new IntermediateLanguageResult(null, "This language worker cannot show IL. Restart the language service."));
    /// <summary>The members of the type declared at the position that are declared in other files: other parts of it, and its source base types.</summary>
    Task<TypeMembersResult> GetTypeMembersAsync(DocumentPositionRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new TypeMembersResult(request.Version, []));
    Task<IReadOnlyList<SourceLocation>> FindReferencesAsync(DocumentPositionRequest request, CancellationToken cancellationToken);
    /// <summary>The solution's outgoing HttpClient calls, Refit-style interfaces and ASP.NET Core endpoints, as requests the API client can send.</summary>
    Task<HttpCallSearchResult> FindHttpCallsAsync(HttpCallSearchRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new HttpCallSearchResult([], false, "This language worker cannot search for HTTP calls. Restart WpfStudio."));
    /// <summary>Implementations of an interface or abstract member, overrides of a virtual member, or types derived from the type at the position.</summary>
    Task<IReadOnlyList<SourceLocation>> FindImplementationsAsync(DocumentPositionRequest request, CancellationToken cancellationToken);
    /// <summary>The calls to a method, property, constructor, event or indexer, including calls through the interface members and base members it implements or overrides.</summary>
    Task<CallHierarchyResult> FindCallersAsync(CallHierarchyRequest request, CancellationToken cancellationToken);
    /// <summary>The methods, constructors, properties and events the body of a member calls.</summary>
    Task<CallHierarchyResult> FindCallsFromAsync(CallHierarchyRequest request, CancellationToken cancellationToken);
    /// <summary>The base types, interfaces and derived types of the type at a position, or of the type the request's id names.</summary>
    Task<TypeHierarchyResult> GetTypeHierarchyAsync(TypeHierarchyRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new TypeHierarchyResult("", null, [], Status: "This language worker cannot show type hierarchies. Restart the workspace."));
    /// <summary>What the member or type at a position overrides, implements or derives from, nearest first.</summary>
    Task<BaseTargetsResult> FindBasesAsync(TypeHierarchyRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new BaseTargetsResult("", [], "This language worker cannot go to base members. Restart the workspace."));
    Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolsAsync(SymbolSearchRequest request, CancellationToken cancellationToken);
    Task<SymbolReferenceResult> FindSymbolReferencesAsync(SymbolReferenceRequest request, CancellationToken cancellationToken);
    Task<WorkspaceEditResult> FormatDocumentAsync(DocumentRequest request, CancellationToken cancellationToken);
    /// <summary>As <see cref="FormatDocumentAsync"/> for the statements and members a range touches.</summary>
    Task<WorkspaceEditResult> FormatRangeAsync(FormatRangeRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new WorkspaceEditResult([], ["This language worker cannot format a selection. Restart the workspace."]));
    Task<WorkspaceEditResult> FormatXamlAsync(XamlFormattingRequest request, CancellationToken cancellationToken);
    /// <summary>Formats, sorts and removes usings, and applies configured code style to one C# document; computes the edits only.</summary>
    Task<WorkspaceEditResult> CleanupDocumentAsync(CodeCleanupRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new WorkspaceEditResult([], ["This language worker does not support code cleanup. Restart WpfStudio."]));
    /// <summary>As <see cref="CleanupDocumentAsync"/> for every C# file of a project or the solution.</summary>
    Task<WorkspaceEditResult> CleanupScopeAsync(CodeCleanupScopeRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new WorkspaceEditResult([], ["This language worker does not support code cleanup. Restart WpfStudio."]));
    Task<WorkspaceEditResult> RenameAsync(RenameRequest request, CancellationToken cancellationToken);
    /// <summary>The parameters of the member at the position, and how far a change to them reaches.</summary>
    Task<ChangeSignatureInfo> GetChangeSignatureAsync(ChangeSignatureRequest request, CancellationToken cancellationToken)
        => Task.FromException<ChangeSignatureInfo>(new NotSupportedException("This language worker cannot change signatures. Restart WpfStudio."));
    /// <summary>Computes, but does not apply, the solution-wide edit that gives the member a new parameter list.</summary>
    Task<WorkspaceEditResult> ChangeSignatureAsync(ChangeSignatureApplyRequest request, CancellationToken cancellationToken)
        => Task.FromException<WorkspaceEditResult>(new NotSupportedException("This language worker cannot change signatures. Restart WpfStudio."));
    /// <summary>Computes, but does not apply, a <see cref="BodyRefactoringKinds"/> refactoring.</summary>
    Task<WorkspaceEditResult> RefactorMemberAsync(BodyRefactoringRequest request, CancellationToken cancellationToken)
        => Task.FromException<WorkspaceEditResult>(new NotSupportedException("This language worker cannot do this refactoring. Restart WpfStudio."));
    Task<WorkspaceEditResult> RefactorAsync(RefactorRequest request, CancellationToken cancellationToken);
    /// <summary>Generate constructor, Equals and GetHashCode or overrides, extract interface and pull members up, where they apply at a position, with their choices.</summary>
    Task<MemberRefactoringsResult> GetMemberRefactoringsAsync(MemberRefactoringsRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new MemberRefactoringsResult(request.Version, []));
    /// <summary>Computes, but does not apply, the edits of a member refactoring with the chosen members and options.</summary>
    Task<WorkspaceEditResult> ApplyMemberRefactoringAsync(ApplyMemberRefactoringRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new WorkspaceEditResult([], ["This language worker does not support member refactorings. Restart WpfStudio."]));
    /// <summary>Semantic colouring and inline parameter-name and type hints for a synchronized C# document.</summary>
    Task<EditorDecorationsResult> GetEditorDecorationsAsync(DocumentRequest request, CancellationToken cancellationToken);
    /// <summary>The pieces of syntax around a selection, smallest first; what "extend selection" grows to.</summary>
    Task<IReadOnlyList<SourceRange>> GetSelectionRangesAsync(SyntaxRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// The namespaces that the C# code of a range takes its types and extension methods from by their short names, for a paste elsewhere.
    /// The text is what the file held as the code was copied: cutting it has changed the file since.
    /// </summary>
    Task<IReadOnlyList<string>> GetUsedNamespacesAsync(SyntaxRequest request, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<string>>([]);
    /// <summary>Those of the namespaces that the target knows and has no using for.</summary>
    Task<IReadOnlyList<string>> GetMissingUsingsAsync(MissingUsingsRequest request, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<string>>([]);
    /// <summary>The types and members a C# text declares, in order.</summary>
    Task<IReadOnlyList<OutlineEntry>> GetOutlineAsync(SyntaxRequest request, CancellationToken cancellationToken);
    /// <summary>Code metrics of one project's C# code, per type and member, generated code left out. Only ever asked for by the user.</summary>
    Task<CodeMetricsResult> GetCodeMetricsAsync(CodeMetricsRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new CodeMetricsResult(request.Generation, false, request.ProjectPath, "", [], [], Status: "This language worker cannot calculate code metrics. Restart WpfStudio."));
    /// <summary>C# and XAML reference counts for the declarations in a synchronized C# document.</summary>
    Task<CodeLensResult> GetCodeLensAsync(DocumentRequest request, CancellationToken cancellationToken);
    /// <summary>Errors in the projects edits have reached, including in files that are not open.</summary>
    Task<ProjectErrorsResult> GetProjectErrorsAsync(CancellationToken cancellationToken);
    /// <summary>The solution's tests, found by their attributes without building anything.</summary>
    Task<IReadOnlyList<TestMethodEntry>> GetTestsAsync(CancellationToken cancellationToken);
    /// <summary>The tests that changes to these files can affect: those declared in them, and those of dependent test projects that use what they declare.</summary>
    Task<AffectedTestsResult> GetAffectedTestsAsync(AffectedTestsRequest request, CancellationToken cancellationToken)
        => Task.FromResult(new AffectedTestsResult([], 0, [], Status: "This language worker cannot work out affected tests. Restart the workspace."));
    /// <summary>The BenchmarkDotNet benchmarks of the open solution's projects: their classes, methods, parameters and baselines.</summary>
    Task<BenchmarkCatalog> GetBenchmarksAsync(CancellationToken cancellationToken)
        => Task.FromResult(new BenchmarkCatalog([], [], Status: "This language worker cannot find benchmarks. Restart the workspace."));
    /// <summary>Roslyn's C# code fixes for diagnostics at the span and refactorings available there.</summary>
    Task<CodeActionsResult> GetCodeActionsAsync(CodeActionsRequest request, CancellationToken cancellationToken);
    /// <summary>Computes, but does not apply, the edits of an action returned by <see cref="GetCodeActionsAsync"/>.</summary>
    Task<WorkspaceEditResult> ApplyCodeActionAsync(ApplyCodeActionRequest request, CancellationToken cancellationToken);
    /// <summary>Computes, but does not apply, the edits that suppress one C# problem in source or in the project's suppression file.</summary>
    Task<WorkspaceEditResult> SuppressDiagnosticAsync(SuppressDiagnosticRequest request, CancellationToken cancellationToken);
}

public enum BuildOperation { Restore, Build, Rebuild, Clean, Run, Test }
/// <summary>
/// <paramref name="SolutionPath"/> is the solution a project is built from; Visual Studio's MSBuild receives its folder as SolutionDir, as Visual Studio passes it.
/// <paramref name="NoDependencies"/> leaves the projects a project references alone: they are not built, cleaned or restored with it.
/// <paramref name="Projects"/> are the project files of the solution at <paramref name="Path"/> to work on, for a solution only part of which is loaded; null is all of them.
/// <paramref name="NoBuild"/> makes Run start what the last build produced.
/// </summary>
public sealed record BuildRequest(string Path, BuildOperation Operation = BuildOperation.Build, string Configuration = "Debug", string? TargetFramework = null, string? LaunchProfile = null, string? Arguments = null, bool XamlDebuggingInformation = false,
    string? SolutionPath = null, bool NoDependencies = false, IReadOnlyList<string>? Projects = null, bool NoBuild = false);
/// <summary>What Run and Debug build before they start the startup project.</summary>
public enum BuildBeforeRun
{
    /// <summary>The startup project and the projects it references, as a build of the project does.</summary>
    StartupProjectAndReferences,
    /// <summary>The startup project alone: its references are used as they were last built.</summary>
    StartupProjectOnly,
    /// <summary>Nothing: the program the last build produced is started.</summary>
    Nothing
}
public sealed record BuildOutputEvent(string Text, bool IsError = false, WorkspaceDiagnostic? Diagnostic = null);
public sealed record BuildResult(int ExitCode, bool Cancelled, IReadOnlyList<WorkspaceDiagnostic> Diagnostics);
public sealed record LaunchProfile(string Name, string? CommandName, string? CommandLineArgs, string? WorkingDirectory, IReadOnlyDictionary<string, string> EnvironmentVariables, string? ExecutablePath = null);
public sealed record LaunchTarget(string ProjectPath, string Name, IReadOnlyList<string> TargetFrameworks, IReadOnlyList<LaunchProfile> Profiles);
public sealed record ResolvedLaunch(string Program, string WorkingDirectory, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment);
