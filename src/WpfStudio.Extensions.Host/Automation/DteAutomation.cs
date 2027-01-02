using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using WpfStudio.Extensions.Host.Automation.Builds;
using WpfStudio.Extensions.Host.Automation.Debugging;
using WpfStudio.Extensions.Host.Automation.Commands;
using WpfStudio.Extensions.Host.Automation.Happenings;
using WpfStudio.Extensions.Host.Automation.Panes;
using WpfStudio.Extensions.Host.Automation.Projects;
using WpfStudio.Extensions.Host.Automation.Texts;

namespace WpfStudio.Extensions.Host.Automation;

/// <summary>
/// The top of the automation model. Its members are those of <see cref="IDteObject"/> that work.
/// </summary>
internal sealed class DteAutomation : AutomationObject
{
    private readonly SolutionAutomation _solution;

    /// <summary>
    /// Creates the top of the model.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="messenger">Tells of what happens.</param>
    public DteAutomation(IAutomation automation, IMessenger messenger)
        : base(automation)
    {
        var builds = new BuildAutomation(automation, messenger);
        _solution = new SolutionAutomation(automation, builds);
        Solution = PartialObject.Of<ISolutionObjects>(_solution);
        Documents = PartialObject.Of<EnvDTE.Documents>(new DocumentsAutomation(automation));
        Events = PartialObject.Of<EnvDTE80.Events2>(new EventsAutomation(automation, messenger));
        StatusBar = PartialObject.Of<StatusBar>(new StatusBarAutomation(automation));
        ItemOperations = PartialObject.Of<ItemOperations>(new ItemOperationsAutomation(automation));
        Commands = PartialObject.Of<EnvDTE80.Commands2>(new CommandsAutomation(automation));
        SelectedItems = PartialObject.Of<SelectedItems>(new SelectedItemsAutomation(automation));
        Windows = PartialObject.Of<EnvDTE.Windows>(new WindowsAutomation(automation));
        MainWindow = PartialObject.Of<EnvDTE80.Window2>(new MainWindowAutomation(automation));
        ToolWindows = PartialObject.Of<EnvDTE80.ToolWindows>(new ToolWindowsAutomation(automation));
        UndoContext = PartialObject.Of<UndoContext>(new UndoAutomation(automation));
        Debugger = PartialObject.Of<EnvDTE80.Debugger2>(new DebuggerAutomation(automation));
    }

    // The name that extensions know: some read it before they do anything.
    public string Name => "Microsoft Visual Studio";

    public string Version => "18.0";

    public string Edition => "WpfStudio";

    public string FileName => Environment.ProcessPath ?? "";

    public string FullName => FileName;

    public string CommandLineArguments => string.Join(' ', Environment.GetCommandLineArgs().Skip(1));

    public int LocaleID => System.Globalization.CultureInfo.CurrentUICulture.LCID;

    public string RegistryRoot => @"Software\WpfStudio\Extensions";

    public bool UserControl { get; set; } = true;

    public bool SuppressUI { get; set; }

    public DTE Application => DTE;

    public Solution Solution { get; }

    public EnvDTE.Documents Documents { get; }

    public Document? ActiveDocument => Automation.Running.Active is { } active ? Automation.Of(active) : null;

    public Events Events { get; }

    public object CommandBars { get; } = PartialObject.Of<Microsoft.VisualStudio.CommandBars.CommandBars>(new CommandBarsAutomation());

    public StatusBar StatusBar { get; }

    public ItemOperations ItemOperations { get; }

    public EnvDTE.Commands Commands { get; }

    public SelectedItems SelectedItems { get; }

    public EnvDTE.Windows Windows { get; }

    public Window MainWindow { get; }

    public Window ActiveWindow => ActiveDocument?.ActiveWindow ?? MainWindow;

    public EnvDTE80.ToolWindows ToolWindows { get; }

    public UndoContext UndoContext { get; }

    public Debugger Debugger { get; }

    public vsIDEMode Mode => Debugger.CurrentMode == dbgDebugMode.dbgDesignMode ? vsIDEMode.vsIDEModeDesign : vsIDEMode.vsIDEModeDebug;

    public object ActiveSolutionProjects => _solution.Active;

    public void ExecuteCommand(string CommandName, string CommandArgs = "")
    {
        if (!Automation.Commands.RunByName(CommandName, CommandArgs))
        {
            throw new ArgumentException($"Command \"{CommandName}\" is not valid.", nameof(CommandName));
        }
    }

    public Window? OpenFile(string ViewKind, string FileName) => ItemOperations.OpenFile(FileName, ViewKind);

    public bool get_IsOpenFile(string ViewKind, string FileName) => ItemOperations.IsFileOpen(FileName, ViewKind);

    public Properties get_Properties(string Category, string Page) => SettingsAutomation.Create(Automation, Category, Page);

    public uint GetThemeColor(EnvDTE80.vsThemeColors Element) => Automation.Ide.Theme.ColorOf(Element.ToString().Replace("vsThemeColor", "", StringComparison.Ordinal));

    public void Quit() => Automation.Commands.RunByName("File.Exit", argument: null);
}
