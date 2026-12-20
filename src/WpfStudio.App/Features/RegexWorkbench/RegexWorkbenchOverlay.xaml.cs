using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;

namespace WpfStudio.App.Features.RegexWorkbench;

/// <summary>
/// The workbench's overlay. The pattern and the sample are text editors, so matches can be painted behind the sample and the
/// error marked in the pattern; this keeps their text and the view model's in step. The view is built the first time the
/// workbench opens, so it reads the model's state then, and follows it from there.
/// </summary>
public partial class RegexWorkbenchOverlay : UserControl
{
    private readonly RegexWorkbenchMatchRenderer _matches;
    private readonly RegexWorkbenchErrorRenderer _error;
    private RegexWorkbenchViewModel? _model;
    private bool _pushing;

    public RegexWorkbenchOverlay()
    {
        InitializeComponent();
        _matches = new(SampleEditor);
        SampleEditor.TextArea.TextView.BackgroundRenderers.Add(_matches);
        _error = new(PatternEditor);
        PatternEditor.TextArea.TextView.BackgroundRenderers.Add(_error);
        PatternEditor.TextChanged += (_, _) => Pull(() => _model!.Pattern = PatternEditor.Text);
        SampleEditor.TextChanged += (_, _) => Pull(() => _model!.Sample = SampleEditor.Text);
        Loaded += (_, _) => Attach(DataContext as RegexWorkbenchViewModel);
        Unloaded += (_, _) => Attach(null);
        DataContextChanged += (_, _) =>
        {
            if (IsLoaded) Attach(DataContext as RegexWorkbenchViewModel);
        };
        IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is true) _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => PatternEditor.TextArea.Focus());
        };
    }

    private void Attach(RegexWorkbenchViewModel? model)
    {
        if (ReferenceEquals(model, _model)) return;
        if (_model is { } old)
        {
            old.PropertyChanged -= ModelChanged;
            old.SampleSelectionRequested -= SelectSample;
            old.PatternSelectionRequested -= SelectPattern;
        }
        _model = model;
        if (model is null) return;
        model.PropertyChanged += ModelChanged;
        model.SampleSelectionRequested += SelectSample;
        model.PatternSelectionRequested += SelectPattern;
        Push(PatternEditor, model.Pattern);
        Push(SampleEditor, model.Sample);
        _matches.Show(model.Highlights);
        _error.Show(model.ErrorOffset);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_model is not { } model) return;
        switch (args.PropertyName)
        {
            case nameof(RegexWorkbenchViewModel.Pattern):
                Push(PatternEditor, model.Pattern);
                break;
            case nameof(RegexWorkbenchViewModel.Sample):
                Push(SampleEditor, model.Sample);
                break;
            case nameof(RegexWorkbenchViewModel.Highlights):
                _matches.Show(model.Highlights);
                break;
            case nameof(RegexWorkbenchViewModel.ErrorOffset):
                _error.Show(model.ErrorOffset);
                break;
        }
    }

    /// <summary>Gives the model what was typed. The change it raises is not pushed back, so a large sample is not copied twice per key.</summary>
    private void Pull(Action update)
    {
        if (_pushing || _model is null) return;
        _pushing = true;
        try
        {
            update();
        }
        finally
        {
            _pushing = false;
        }
    }

    /// <summary>Puts the model's text in the editor when it differs, such as a loaded or saved expression.</summary>
    private void Push(TextEditor editor, string text)
    {
        if (_pushing || editor.Text == text) return;
        _pushing = true;
        try
        {
            editor.Text = text;
        }
        finally
        {
            _pushing = false;
        }
    }

    private void SelectSample(int start, int length) => Select(SampleEditor, start, length);
    private void SelectPattern(int start, int length) => Select(PatternEditor, start, length);

    private static void Select(TextEditor editor, int start, int length)
    {
        var textLength = editor.Document.TextLength;
        start = Math.Clamp(start, 0, textLength);
        length = Math.Clamp(length, 0, textLength - start);
        editor.Select(start, length);
        var location = editor.Document.GetLocation(start);
        editor.ScrollTo(location.Line, location.Column);
    }
}
