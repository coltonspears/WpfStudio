using System.IO;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// A project as extensions see it: a tree of numbered files and folders with properties. Its members are those of <see cref="IProjectHierarchy"/> that work.
/// </summary>
internal sealed class ProjectObject
{
    private const int MemberNotFound = unchecked((int)0x80020003);

    private readonly ProjectServices _services;
    private readonly HierarchyNotifier _notifier = new();
    private Microsoft.VisualStudio.OLE.Interop.IServiceProvider? _site;

    /// <summary>
    /// Creates the object of a project.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="id">Its id in the solution.</param>
    /// <param name="services">What it needs from others.</param>
    public ProjectObject(IdeProject project, Guid id, ProjectServices services)
    {
        _services = services;
        Id = id;
        Project = project;
        Tree = new ProjectTree(project);
        Interface = PartialObject.Of<IProjectHierarchy>(this);
    }

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public IProjectHierarchy Interface { get; }

    /// <summary>
    /// The project's id in the solution.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// The project now.
    /// </summary>
    public IdeProject Project { get; private set; }

    /// <summary>
    /// Its folders and files.
    /// </summary>
    public ProjectTree Tree { get; }

    /// <summary>
    /// The project file's path, as solution files write it.
    /// </summary>
    public string UniqueName => _services.Workspace.Solution is { Folder.Length: > 0 } solution ? Path.GetRelativePath(solution.Folder, Project.Path) : Project.Path;

    /// <summary>
    /// Takes over another state of the project.
    /// </summary>
    /// <param name="project">The project now.</param>
    /// <returns>What came and went. Null when the files are the same.</returns>
    public ProjectFilesChangedMessage? Update(IdeProject project)
    {
        var before = Tree.All.ToDictionary(node => node.Id);
        Project = project;
        Tree.Update(project);
        var after = Tree.All.ToDictionary(node => node.Id);
        var change = new ProjectFilesChangedMessage(
            this,
            [.. after.Values.Where(node => !before.ContainsKey(node.Id))],
            [.. before.Values.Where(node => !after.ContainsKey(node.Id))]);
        if (change.Added.Count == 0 && change.Removed.Count == 0)
        {
            return null;
        }

        _notifier.Tell(change);

        return change;
    }

    public int SetSite(Microsoft.VisualStudio.OLE.Interop.IServiceProvider psp)
    {
        _site = psp;

        return VSConstants.S_OK;
    }

    public int GetSite(out Microsoft.VisualStudio.OLE.Interop.IServiceProvider? ppSP)
    {
        ppSP = _site;

        return _site is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    public int QueryClose(out int pfCanClose)
    {
        pfCanClose = 1;

        return VSConstants.S_OK;
    }

    public int GetGuidProperty(uint itemid, int propid, out Guid pguid)
    {
        pguid = Tree.Find(itemid) is not { } node ? Guid.Empty : (propid, node.Kind) switch
        {
            ((int)__VSHPROPID.VSHPROPID_TypeGuid, ItemKind.Root)      => ProjectKinds.Of(Project.Path, Project.IsSdkStyle),
            ((int)__VSHPROPID.VSHPROPID_TypeGuid, ItemKind.Folder)    => new Guid(EnvDTE.Constants.vsProjectItemKindPhysicalFolder),
            ((int)__VSHPROPID.VSHPROPID_TypeGuid, ItemKind.File)      => new Guid(EnvDTE.Constants.vsProjectItemKindPhysicalFile),
            ((int)__VSHPROPID.VSHPROPID_ProjectIDGuid, ItemKind.Root) => Id,
            _                                                         => Guid.Empty
        };

        return pguid == Guid.Empty ? MemberNotFound : VSConstants.S_OK;
    }

    public int GetProperty(uint itemid, int propid, out object? pvar)
    {
        pvar = Tree.Find(itemid) is { } node ? ValueOf(node, propid) : null;

        return pvar is null ? MemberNotFound : VSConstants.S_OK;
    }

    public int GetNestedHierarchy(uint itemid, ref Guid iidHierarchyNested, out nint ppHierarchyNested, out uint pitemidNested)
    {
        ppHierarchyNested = 0;
        pitemidNested = VSConstants.VSITEMID_NIL;

        return VSConstants.E_FAIL;
    }

    public int GetCanonicalName(uint itemid, out string? pbstrName) => GetMkDocument(itemid, out pbstrName);

    public int ParseCanonicalName(string pszName, out uint pitemid)
    {
        pitemid = pszName is null ? VSConstants.VSITEMID_NIL : Tree.Find(pszName)?.Id ?? VSConstants.VSITEMID_NIL;

        return pitemid == VSConstants.VSITEMID_NIL ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    public int AdviseHierarchyEvents(IVsHierarchyEvents pEventSink, out uint pdwCookie) => _notifier.Add(pEventSink, out pdwCookie);

    public int UnadviseHierarchyEvents(uint dwCookie) => _notifier.Remove(dwCookie);

    public int IsDocumentInProject(string pszMkDocument, out int pfFound, VSDOCUMENTPRIORITY[]? pdwPriority, out uint pitemid)
    {
        pitemid = Tree.Find(pszMkDocument)?.Id ?? VSConstants.VSITEMID_NIL;
        pfFound = pitemid == VSConstants.VSITEMID_NIL ? 0 : 1;
        if (pdwPriority is [_, ..])
        {
            pdwPriority[0] = pfFound == 0 ? VSDOCUMENTPRIORITY.DP_Unsupported : VSDOCUMENTPRIORITY.DP_Standard;
        }

        return VSConstants.S_OK;
    }

    public int GetMkDocument(uint itemid, out string? pbstrMkDocument)
    {
        pbstrMkDocument = Tree.Find(itemid)?.Path;

        return pbstrMkDocument is null ? VSConstants.E_INVALIDARG : VSConstants.S_OK;
    }

    public int OpenItem(uint itemid, ref Guid rguidLogicalView, nint punkDocDataExisting, out IVsWindowFrame? ppWindowFrame)
    {
        ppWindowFrame = Tree.Find(itemid) is { Kind: ItemKind.File } node ? _services.Files.Value.Open(node.Path) : null;

        return ppWindowFrame is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    public int GenerateUniqueItemName(uint itemidLoc, string pszExt, string pszSuggestedRoot, out string pbstrItemName)
    {
        var folder = FolderOf(itemidLoc);
        var number = 1;
        while (File.Exists(Path.Combine(folder, $"{pszSuggestedRoot}{number}{pszExt}")))
        {
            number++;
        }

        pbstrItemName = $"{pszSuggestedRoot}{number}{pszExt}";

        return VSConstants.S_OK;
    }

    public int AddItem(uint itemidLoc, VSADDITEMOPERATION dwAddItemOperation, string pszItemName, uint cFilesToOpen, string[]? rgpszFilesToOpen, nint hwndDlgOwner, VSADDRESULT[]? pResult)
    {
        var files = rgpszFilesToOpen ?? [];
        Add(FolderOf(itemidLoc), files);
        if (pResult is [_, ..])
        {
            pResult[0] = files.Length > 0 ? VSADDRESULT.ADDRESULT_Success : VSADDRESULT.ADDRESULT_Failure;
        }

        return files.Length > 0 ? VSConstants.S_OK : VSConstants.E_NOTIMPL;
    }

    public int RemoveItem(uint dwReserved, uint itemid, out int pfResult)
    {
        pfResult = 0;
        if (Tree.Find(itemid) is not { Kind: ItemKind.File } node)
        {
            return VSConstants.E_INVALIDARG;
        }

        Remove(node);
        pfResult = 1;

        return VSConstants.S_OK;
    }

    public int GetPropertyValue(string pszPropName, string pszConfigName, uint storage, out string? pbstrPropValue)
    {
        pbstrPropValue = Read(pszPropName);

        // What extensions see for a property that isn't there.
        const int notSet = unchecked((int)0x8004036C);

        return pbstrPropValue is null ? notSet : VSConstants.S_OK;
    }

    public int GetItemAttribute(uint item, string pszAttributeName, out string? pbstrAttributeValue)
    {
        pbstrAttributeValue = pszAttributeName is "BuildAction" or "ItemType" ? Tree.Find(item)?.BuildAction : null;

        return pbstrAttributeValue is null ? VSConstants.E_FAIL : VSConstants.S_OK;
    }

    /// <summary>
    /// Reads a build property.
    /// </summary>
    /// <param name="name">The property.</param>
    /// <returns>Its value, or null.</returns>
    public string? Read(string name) =>
        _services.Workspace.Solution is { } solution ? ProjectProperties.Read(Project, solution, _services.Workspace.Configuration, name) : null;

    /// <summary>
    /// Adds files to the project. Files from elsewhere are copied into the folder first.
    /// </summary>
    /// <param name="folder">The folder they go to.</param>
    /// <param name="files">The files.</param>
    public void Add(string folder, IReadOnlyList<string> files)
    {
        var own = files.Select(file => Bring(file, folder)).ToList();
        UiWait.For(() => _services.Workspace.AddFilesAsync(Project.Path, own));
    }

    /// <summary>
    /// Takes a file out of the project. It stays on disk.
    /// </summary>
    /// <param name="node">The file.</param>
    public void Remove(ProjectNode node) => UiWait.For(() => _services.Workspace.RemoveFilesAsync(Project.Path, [node.Path]));

    private static object Number(uint id) => unchecked((int)id);

    private string Bring(string file, string folder)
    {
        var isInside = Path.GetFullPath(file).StartsWith(Project.Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        if (isInside)
        {
            return Path.GetFullPath(file);
        }

        var copy = Path.Combine(folder, Path.GetFileName(file));
        File.Copy(file, copy, overwrite: false);

        return copy;
    }

    private string FolderOf(uint id) => Tree.Find(id) switch
    {
        { Kind: ItemKind.Folder } folder => folder.Path,
        { Kind: ItemKind.File } file     => Path.GetDirectoryName(file.Path) ?? Project.Folder,
        _                                => Project.Folder
    };

    private object? ValueOf(ProjectNode node, int property) => (__VSHPROPID)property switch
    {
        __VSHPROPID.VSHPROPID_Parent                                                     => Number(node.Parent?.Id ?? VSConstants.VSITEMID_NIL),
        __VSHPROPID.VSHPROPID_FirstChild or __VSHPROPID.VSHPROPID_FirstVisibleChild      => Number(node.Children.FirstOrDefault()?.Id ?? VSConstants.VSITEMID_NIL),
        __VSHPROPID.VSHPROPID_NextSibling or __VSHPROPID.VSHPROPID_NextVisibleSibling    => Number(node.Next?.Id ?? VSConstants.VSITEMID_NIL),
        __VSHPROPID.VSHPROPID_Root                                                       => Number(VSConstants.VSITEMID_ROOT),
        __VSHPROPID.VSHPROPID_Name or __VSHPROPID.VSHPROPID_Caption                      => node.Name,
        __VSHPROPID.VSHPROPID_SaveName or __VSHPROPID.VSHPROPID_EditLabel                => Path.GetFileName(node.Path),
        __VSHPROPID.VSHPROPID_Expandable                                                 => node.Children.Count > 0,
        __VSHPROPID.VSHPROPID_IsHiddenItem or __VSHPROPID.VSHPROPID_IsNonMemberItem      => false,
        __VSHPROPID.VSHPROPID_ItemDocCookie                                              => Number(_services.Files.Value.CookieOf(node.Path)),
        __VSHPROPID.VSHPROPID_ExtObject or __VSHPROPID.VSHPROPID_BrowseObject            => node.Kind == ItemKind.Root ? _services.Automation.Value.Of(this) : _services.Automation.Value.Of(this, node),
        _ when node.Kind == ItemKind.Root                                                => ValueOfProject(property),
        _                                                                                => null
    };

    private object? ValueOfProject(int property) => property switch
    {
        (int)__VSHPROPID.VSHPROPID_ProjectDir                 => Project.Folder,
        (int)__VSHPROPID.VSHPROPID_TypeName                   => Path.GetExtension(Project.Path).TrimStart('.'),
        (int)__VSHPROPID.VSHPROPID_DefaultNamespace           => Read("RootNamespace"),
        (int)__VSHPROPID5.VSHPROPID_ProjectCapabilities       => ProjectKinds.CapabilitiesOf(Project),
        (int)__VSHPROPID4.VSHPROPID_TargetFrameworkMoniker    => Project.TargetFrameworkMoniker,
        _                                                     => null
    };
}
