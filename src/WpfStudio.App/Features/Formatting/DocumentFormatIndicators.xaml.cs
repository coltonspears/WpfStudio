using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Features.Formatting;

/// <summary>
/// The status bar entries for the active document's encoding and line endings. Line breaks are counted again once typing
/// pauses, for the active document only, so a keystroke costs nothing here.
/// </summary>
public partial class DocumentFormatIndicators : UserControl
{
    private readonly DispatcherTimer _recount;
    private ShellViewModel? _shell;
    private EditorViewModel? _watched;

    public DocumentFormatIndicators()
    {
        InitializeComponent();
        _recount = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _recount.Tick += (_, _) =>
        {
            _recount.Stop();
            _watched?.RefreshLineEndings();
        };
        DataContextChanged += (_, _) => Attach(DataContext as ShellViewModel);
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as ShellViewModel);
    }

    private void Attach(ShellViewModel? shell)
    {
        if (!ReferenceEquals(_shell, shell))
        {
            if (_shell is not null) _shell.PropertyChanged -= ShellPropertyChanged;
            _shell = shell;
            if (_shell is not null) _shell.PropertyChanged += ShellPropertyChanged;
        }
        Watch(_shell?.ActiveDocument);
    }

    private void ShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.ActiveDocument)) Watch(_shell?.ActiveDocument);
    }

    // The document that became active may have been edited while another was shown, so it is counted at once.
    private void Watch(EditorViewModel? editor)
    {
        if (ReferenceEquals(_watched, editor)) return;
        if (_watched is not null) _watched.State.ContentChanged -= ContentChanged;
        _recount.Stop();
        _watched = editor;
        if (_watched is null) return;
        _watched.State.ContentChanged += ContentChanged;
        _watched.RefreshLineEndings();
    }

    private void ContentChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.InvokeAsync(() => ContentChanged(sender, e));
            return;
        }
        _recount.Stop();
        _recount.Start();
    }

    private void ShowEncodings(object sender, RoutedEventArgs e)
    {
        if (_shell is not { ActiveDocument: { } editor } shell) return;
        var state = editor.State;
        var choices = TextEncodings.ChoicesFor(state.Encoding);
        var onDisk = state.DiskHash is not null;
        var reopen = new MenuItem
        {
            Header = "_Reopen with encoding",
            IsEnabled = onDisk,
            ToolTip = onDisk ? "Read the file again as the chosen encoding. Its bytes are not changed." : "The file is not saved yet, so there is nothing to read again.",
        };
        ToolTipService.SetShowOnDisabled(reopen, true);
        var save = new MenuItem
        {
            Header = "_Save with encoding",
            IsEnabled = !editor.IsReadOnly,
            ToolTip = "Save the file now in the chosen encoding. It stays in that encoding while it is open.",
        };
        foreach (var choice in choices)
        {
            var current = TextEncodings.Same(choice.Encoding, state.Encoding);
            reopen.Items.Add(Item(choice.Label, current, () => shell.ReopenWithEncodingCommand.Execute(choice)));
            save.Items.Add(Item(choice.Label, current, () => shell.SaveWithEncodingCommand.Execute(choice)));
        }
        Open(EncodingButton, reopen, save);
    }

    private void ShowLineEndings(object sender, RoutedEventArgs e)
    {
        if (_shell is not { ActiveDocument: { } editor }) return;
        editor.RefreshLineEndings();
        var kind = editor.LineEndingKind;
        var canConvert = !editor.IsReadOnly && kind != LineEndingKind.None;
        var header = kind switch
        {
            LineEndingKind.None => "No line breaks to convert yet",
            _ when editor.IsReadOnly => "This file is read-only",
            _ => "Convert this file's line endings to",
        };
        var crlf = Item("CRLF (Windows)", kind == LineEndingKind.CrLf, () => editor.ConvertLineEndingsCommand.Execute("\r\n"));
        var lf = Item("LF (Unix, macOS)", kind == LineEndingKind.Lf, () => editor.ConvertLineEndingsCommand.Execute("\n"));
        crlf.IsEnabled = lf.IsEnabled = canConvert;
        Open(LineEndingButton, new MenuItem { Header = header, IsEnabled = false }, crlf, lf);
    }

    private static MenuItem Item(string header, bool isChecked, Action action)
    {
        var item = new MenuItem { Header = header, IsChecked = isChecked };
        item.Click += (_, _) => action();
        return item;
    }

    // Opened from the keyboard too (Space or Enter on the focused button), so the first item takes focus.
    private static void Open(Button target, params Control[] items)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Top };
        foreach (var item in items) menu.Items.Add(item);
        menu.Opened += (_, _) =>
        {
            if (items.FirstOrDefault(item => item.IsEnabled) is { } first) Keyboard.Focus(first);
        };
        menu.IsOpen = true;
    }
}

/// <summary>An encoding as the status bar names it, such as "UTF-8 with BOM".</summary>
public sealed class EncodingLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is Encoding encoding ? TextEncodings.Label(encoding) : "";
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
