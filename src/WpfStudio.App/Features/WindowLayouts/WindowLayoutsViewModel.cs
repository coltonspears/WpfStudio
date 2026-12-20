using System.Collections.ObjectModel;
using System.IO;
using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Contracts;
using WpfStudio.Core.Layout;

namespace WpfStudio.App.Features.WindowLayouts;

/// <summary>A layout in the Apply layout menu and the command palette; the first nine carry a number.</summary>
public sealed record WindowLayoutChoice(string Name, int Number)
{
    /// <summary>The menu text, with the number as its access key and the name's own underscores kept as text.</summary>
    public string Header => (Number <= 9 ? $"_{Number} " : "") + Name.Replace("_", "__", StringComparison.Ordinal);
    public string PaletteLabel => Number <= 9 ? $"Apply layout {Number}: {Name}" : $"Apply layout: {Name}";
}

/// <summary>An entry of a rule's dropdown: a layout, or <see cref="WindowLayoutsViewModel.DontSwitch"/>.</summary>
public sealed record WindowLayoutRuleChoice(string Value, string Label);

/// <summary>
/// Named window layouts and the rules that switch between them. When a rule starts to apply, for example because debugging
/// started, the arrangement on screen is remembered and the rule's layout is shown; when no rule applies any more, what the
/// person changed meanwhile is saved into that layout and the remembered arrangement returns. Document tabs are never
/// closed or reordered: a layout places the tool panes only. Nothing is read until a layout, a rule or a list is needed.
/// </summary>
public sealed partial class WindowLayoutsViewModel : ObservableObject
{
    /// <summary>The value of a rule that does not switch: an empty string, because a dropdown cannot select an entry whose value is null.</summary>
    public const string DontSwitch = "";
    /// <summary>How high the Debugging layout makes the Debugger's pane when it first creates it, as Show debugger does.</summary>
    private const double DebuggerHeight = 320;
    private readonly IWorkbenchHost _host;
    private readonly WindowLayoutStore _store;
    private IWindowLayoutSurface? _surface;
    private Task<WindowLayoutCatalog>? _loading;
    private WindowLayoutCatalog _catalog = new([.. WindowLayoutNames.BuiltIn.Select(name => new WindowLayoutInfo(name, true, false))], new());
    private WindowLayoutSituation _situation;
    private string? _activeRuleLayout;
    private string? _before;
    // A rule's layout that could not be shown: not tried again until the person changes something, or saving what they left would start it over without end.
    private string? _failedLayout;
    private bool _reconciling, _reconcileAgain, _syncing;

    public WindowLayoutsViewModel(IWorkbenchHost host, WindowLayoutStore store)
    {
        _host = host;
        _store = store;
        Dialog = new(this);
        _syncing = true;
        try
        {
            Show(_catalog);
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>Every layout in the person's order, for the Apply layout menu and the palette.</summary>
    public ObservableCollection<WindowLayoutChoice> Layouts { get; } = [];
    /// <summary>What each rule's dropdown offers: not switching, then every layout.</summary>
    public ObservableCollection<WindowLayoutRuleChoice> RuleChoices { get; } = [];
    /// <summary>The overlay that saves a layout under a name and manages the list.</summary>
    public WindowLayoutDialogViewModel Dialog { get; }
    public WindowLayoutCatalog Catalog => _catalog;
    /// <summary>The layout a rule applied and that is showing now; null while the person's own arrangement shows.</summary>
    public string? ActiveRuleLayout => _activeRuleLayout;
    /// <summary>A switch is under way; for the tests, which wait for it to end.</summary>
    internal bool IsSwitching => _reconciling;

    [ObservableProperty]
    public partial string DebuggingLayout { get; set; } = WindowLayoutNames.Debugging;

    [ObservableProperty]
    public partial string TestingLayout { get; set; } = DontSwitch;

    [ObservableProperty]
    public partial string XamlLayout { get; set; } = DontSwitch;

    partial void OnDebuggingLayoutChanged(string value) => RulesEdited();
    partial void OnTestingLayoutChanged(string value) => RulesEdited();
    partial void OnXamlLayoutChanged(string value) => RulesEdited();

    // ------------------------------------------------------------------ The window
    public void Attach(IWindowLayoutSurface surface) => _surface = surface;

    public void Detach(IWindowLayoutSurface surface)
    {
        if (ReferenceEquals(_surface, surface)) _surface = null;
    }

    /// <summary>Called when debugging, a test run or the active file changes; switches layouts when that changes which rule applies.</summary>
    public void SetSituation(WindowLayoutSituation situation)
    {
        if (situation == _situation) return;
        _situation = situation;
        _failedLayout = null;
        if (_surface is not null) _ = _host.GuardAsync(ReconcileAsync);
    }

    /// <summary>The window put a whole arrangement in place by itself (the saved layout at start-up): no rule's layout is showing, and the rules are looked at again.</summary>
    public void ArrangementReplaced()
    {
        _activeRuleLayout = null;
        _before = null;
        if (_surface is not null && _situation != default) _ = _host.GuardAsync(ReconcileAsync);
    }

    /// <summary>
    /// For the saved layout when the window closes or the person saves the current layout while a rule's layout shows: the
    /// arrangement to keep is the one from before the rule applied, with today's tabs, and the rule's layout gets what is on
    /// screen. Null when no rule's layout is showing.
    /// </summary>
    public string? EditingLayout(IWindowLayoutSurface surface)
    {
        if (_activeRuleLayout is not { } active || _before is not { } before || surface.CaptureLayout() is not { } current) return null;
        if (!WindowLayoutNames.Same(active, WindowLayoutNames.Default)) _ = _host.GuardAsync(() => SaveBackAsync(active, current));
        try
        {
            return WindowLayoutXml.KeepDocuments(before, current);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ Commands
    /// <summary>Starts reading the list and the rules, once; for the menu, the palette and the settings page.</summary>
    public void EnsureLoaded() => _host.GuardAsync(EnsureLoadedAsync).Forget();

    [RelayCommand]
    private Task ApplyAsync(string? name) => _host.GuardAsync(async () =>
    {
        await EnsureLoadedAsync();
        if (_catalog.Find(name) is not { } layout)
        {
            _host.ReportStatus($"There is no layout called {name}. Manage layouts lists the ones there are.");
            return;
        }
        if (_surface is null)
        {
            _host.ReportStatus("The window is not ready for a layout yet");
            return;
        }
        if (await ArrangementAsync(layout.Name) is not { } arrangement)
        {
            _host.ReportStatus($"The {layout.Name} layout could not be read. Save it again, or delete it under Manage layouts.");
            return;
        }
        if (Present(arrangement)) _host.ReportStatus($"{layout.Name} layout applied");
    });

    [RelayCommand]
    private Task SaveAsAsync() => _host.GuardAsync(async () =>
    {
        if (_surface?.CaptureLayout() is not { } arrangement)
        {
            _host.ReportStatus("The window is not ready for a layout yet");
            return;
        }
        await EnsureLoadedAsync();
        Dialog.OpenSaveAs(arrangement, WindowLayoutNames.FreeName(_catalog.Names));
    });

    [RelayCommand]
    private Task ManageAsync() => _host.GuardAsync(async () =>
    {
        await EnsureLoadedAsync();
        Dialog.OpenManage();
    });

    // ------------------------------------------------------------------ Changes to the list, for the dialog
    public async Task SaveAsync(string name, string arrangement)
    {
        _failedLayout = null;
        Show(await _store.SaveAsync(name, arrangement));
        _host.ReportStatus($"Layout saved as {WindowLayoutNames.Clean(name)}");
    }

    public async Task RenameAsync(string name, string newName)
    {
        var catalog = await _store.RenameAsync(name, newName);
        // Before Show looks at the rules again, or the showing layout would seem gone and what the person arranged in it be lost.
        if (WindowLayoutNames.Same(_activeRuleLayout, name)) _activeRuleLayout = catalog.Find(newName)?.Name;
        Show(catalog);
    }

    public async Task DeleteAsync(string name)
    {
        _failedLayout = null;
        Show(await _store.DeleteAsync(name));
    }

    public async Task MoveAsync(string name, int position) => Show(await _store.MoveAsync(name, position));

    // ------------------------------------------------------------------ Inside
    private Task<WindowLayoutCatalog> EnsureLoadedAsync() => _loading ??= LoadAsync();

    private async Task<WindowLayoutCatalog> LoadAsync()
    {
        try
        {
            var catalog = await _store.LoadAsync();
            Show(catalog);
            return catalog;
        }
        catch
        {
            _loading = null;
            throw;
        }
    }

    /// <summary>Shows a catalog in the lists and the rules, without the rule properties' own change writing the rules back.</summary>
    private void Show(WindowLayoutCatalog catalog)
    {
        _catalog = catalog;
        _syncing = true;
        try
        {
            Layouts.Clear();
            for (var position = 0; position < catalog.Layouts.Count; position++) Layouts.Add(new(catalog.Layouts[position].Name, position + 1));
            // In place, so that a dropdown whose entry stays keeps it selected.
            WindowLayoutRuleChoice[] choices = [new(DontSwitch, "(don't switch)"), .. catalog.Layouts.Select(layout => new WindowLayoutRuleChoice(layout.Name, layout.Name))];
            for (var position = RuleChoices.Count - 1; position >= 0; position--) if (!choices.Contains(RuleChoices[position])) RuleChoices.RemoveAt(position);
            for (var position = 0; position < choices.Length; position++)
            {
                var existing = RuleChoices.IndexOf(choices[position]);
                if (existing < 0) RuleChoices.Insert(position, choices[position]);
                else if (existing != position) RuleChoices.Move(existing, position);
            }
            DebuggingLayout = catalog.Rules.WhileDebugging ?? DontSwitch;
            TestingLayout = catalog.Rules.WhileTesting ?? DontSwitch;
            XamlLayout = catalog.Rules.WhenXamlActive ?? DontSwitch;
        }
        finally
        {
            _syncing = false;
        }
        Dialog.Refresh(catalog);
        // A rule may have changed, or the layout a rule shows may have gone.
        if (_surface is not null) _ = _host.GuardAsync(ReconcileAsync);
    }

    private void RulesEdited()
    {
        if (_syncing) return;
        _failedLayout = null;
        static string? Rule(string? value) => string.IsNullOrEmpty(value) ? null : value;
        var rules = new WindowLayoutRules { WhileDebugging = Rule(DebuggingLayout), WhileTesting = Rule(TestingLayout), WhenXamlActive = Rule(XamlLayout) };
        _ = _host.GuardAsync(async () =>
        {
            await EnsureLoadedAsync();
            Show(await _store.SaveRulesAsync(rules));
        });
    }

    /// <summary>One switch at a time: a change that arrives during a switch is looked at when it is done.</summary>
    private async Task ReconcileAsync()
    {
        if (_reconciling)
        {
            _reconcileAgain = true;
            return;
        }
        _reconciling = true;
        try
        {
            do
            {
                _reconcileAgain = false;
                await ReconcileOnceAsync();
            } while (_reconcileAgain);
        }
        finally
        {
            _reconciling = false;
        }
    }

    private async Task ReconcileOnceAsync()
    {
        if (_surface is null) return;
        await EnsureLoadedAsync();
        var wanted = WindowLayoutDecision.Choose(_catalog.Rules, _situation, _catalog.Names);
        if (WindowLayoutNames.Same(wanted, _activeRuleLayout) || (wanted is not null && WindowLayoutNames.Same(wanted, _failedLayout))) return;
        if (_surface.CaptureLayout() is not { } current) return;
        // What the person arranged while a rule's layout showed is that layout from now on, as in Visual Studio. Default is the window's own and stays as it is.
        if (_activeRuleLayout is { } leaving)
        {
            if (!WindowLayoutNames.Same(leaving, WindowLayoutNames.Default) && _catalog.Find(leaving) is not null) await SaveBackAsync(leaving, current);
        }
        else _before = current;
        if (wanted is null)
        {
            var before = _before;
            _before = null;
            _activeRuleLayout = null;
            if (before is not null) Present(before);
            return;
        }
        var arrangement = await ArrangementAsync(wanted);
        if (arrangement is null) _host.ReportStatus($"The {wanted} layout could not be read. Save it again, or delete it under Manage layouts.");
        if (arrangement is not null && Present(arrangement))
        {
            _activeRuleLayout = wanted;
            _failedLayout = null;
        }
        else
        {
            _failedLayout = wanted;
            if (_activeRuleLayout is null) _before = null;
        }
    }

    private async Task SaveBackAsync(string name, string arrangement)
    {
        try
        {
            Show(await _store.SaveAsync(name, arrangement));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _host.ReportStatus($"The {name} layout could not be saved: {exception.Message}");
        }
    }

    /// <summary>A layout's arrangement. Debugging and Focus are made from the default arrangement the first time they are used, and kept.</summary>
    private async Task<string?> ArrangementAsync(string name)
    {
        if (_surface?.DefaultLayout is not { } defaults) return null;
        if (WindowLayoutNames.Same(name, WindowLayoutNames.Default)) return defaults;
        if (await _store.ReadAsync(name) is { } saved) return saved;
        var created = WindowLayoutNames.Same(name, WindowLayoutNames.Debugging) ? WindowLayoutXml.WithToolSelected(defaults, Workbenches.Debugger, DebuggerHeight)
            : WindowLayoutNames.Same(name, WindowLayoutNames.Focus) ? WindowLayoutXml.WithToolsHidden(defaults) : null;
        if (created is null) return null;
        await SaveBackAsync(name, created);
        return created;
    }

    /// <summary>Shows an arrangement around the tabs that are open now.</summary>
    private bool Present(string arrangement)
    {
        if (_surface?.CaptureLayout() is not { } current) return false;
        string merged;
        try
        {
            merged = WindowLayoutXml.KeepDocuments(arrangement, current);
        }
        catch (XmlException)
        {
            _host.ReportStatus("That layout's file is damaged. Save the layout again, or delete it under Manage layouts.");
            return false;
        }
        return _surface.ApplyLayout(merged);
    }
}
