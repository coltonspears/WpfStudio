using System.Windows;
using Microsoft.VisualStudio.Text.Editor.DragDrop;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Input;

/// <summary>
/// Gives extensions what is dropped on an editor, if it is of a kind they ask for.
/// </summary>
internal sealed class DropForwarder : IDisposable
{
    private readonly EditorView _view;
    private readonly ViewGuests _guests;
    private readonly IGuardedOperations _guard;
    private IDropHandler? _current;

    /// <summary>
    /// Begins to forward.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="guests">The parts of extensions.</param>
    public DropForwarder(EditorView view, ViewGuests guests)
    {
        _view = view;
        _guests = guests;
        _guard = guests.Guard;
        if (guests.Drops.Any())
        {
            view.Editor.PreviewDragEnter += OnEnter;
            view.Editor.PreviewDragOver += OnOver;
            view.Editor.PreviewDragLeave += OnLeave;
            view.Editor.PreviewDrop += OnDrop;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _view.Editor.PreviewDragEnter -= OnEnter;
        _view.Editor.PreviewDragOver -= OnOver;
        _view.Editor.PreviewDragLeave -= OnLeave;
        _view.Editor.PreviewDrop -= OnDrop;
    }

    private void OnEnter(object sender, DragEventArgs e)
    {
        var fitting = _guests.Drops.Where(part => part.Metadata.Formats.Any(format => e.Data.GetDataPresent(format)));
        var info = Describe(e);
        _current = _guests.Make(fitting, _view, provider => provider.GetAssociatedDropHandler(_view)).FirstOrDefault(handler => handler.IsDropEnabled(info));
        Answer(e, handler => handler.HandleDragStarted(info));
    }

    private void OnOver(object sender, DragEventArgs e) => Answer(e, handler => handler.HandleDraggingOver(Describe(e)));

    private void OnLeave(object sender, DragEventArgs e)
    {
        if (_current is { } handler)
        {
            _current = null;
            _guard.CallExtensionPoint(handler, handler.HandleDragCanceled);
        }
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        Answer(e, handler => handler.HandleDataDropped(Describe(e)));
        _current = null;
    }

    private void Answer(DragEventArgs e, Func<IDropHandler, DragDropPointerEffects> ask)
    {
        if (_current is { } handler)
        {
            var answer = _guard.CallExtensionPoint(handler, () => ask(handler), DragDropPointerEffects.None);
            e.Effects = (DragDropEffects)(int)(answer & (DragDropPointerEffects.Copy | DragDropPointerEffects.Move | DragDropPointerEffects.Link | DragDropPointerEffects.Scroll));
            e.Handled = true;
        }
    }

    private DragDropInfo Describe(DragEventArgs e)
    {
        var place = e.GetPosition(_view.Area.TextView);
        var position = _view.Area.TextView.GetPosition(place + _view.Area.TextView.ScrollOffset);
        var offset = position is { } found ? _view.Area.Document.GetOffset(found.Location) : _view.Area.Document.TextLength;

        return new DragDropInfo(
            new Point(place.X + _view.ViewportLeft, place.Y + _view.ViewportTop),
            e.KeyStates,
            e.Data,
            isInternal: false,
            e.Source,
            e.AllowedEffects,
            new Microsoft.VisualStudio.Text.VirtualSnapshotPoint(_view.PointAt(offset)));
    }
}
