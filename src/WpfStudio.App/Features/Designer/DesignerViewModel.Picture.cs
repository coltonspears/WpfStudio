using System.ComponentModel;
using System.IO;
using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Designer;

/// <summary>
/// When live preview renders, and how large its picture has to be. The host draws a picture that is costly no larger than the canvas
/// shows it, so zooming in afterwards asks for a larger one.
/// </summary>
public sealed partial class DesignerViewModel
{
    /// <summary>How long typing must pause before live preview renders. A render that starts too early is superseded and drained, not killed.</summary>
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(400);
    /// <summary>The same for a view that renders within <see cref="QuickRender"/>, where starting too early costs little.</summary>
    private static readonly TimeSpan ShortTypingPause = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan QuickRender = TimeSpan.FromMilliseconds(200);
    /// <summary>How long the zoom must rest before a larger picture is asked for.</summary>
    private static readonly TimeSpan ZoomPause = TimeSpan.FromMilliseconds(150);

    /// <summary>How long the last render of this document took. Null until there was one.</summary>
    private TimeSpan? _lastRender;
    private string? _renderedRootId;
    private double _pictureScale = 1;
    private CancellationTokenSource? _sharpening;

    /// <summary>The picture in <see cref="DisplayImage"/> with more pixels, once the canvas was zoomed in. Null while the first one is large enough.</summary>
    [ObservableProperty] public partial byte[]? SharperImage { get; private set; }

    /// <summary>
    /// Waits until typing has paused. Text that is not well-formed is in the middle of an edit, a tag that is not closed yet, so it
    /// gets the whole pause before its error is shown.
    /// </summary>
    private async Task WaitForTypingPauseAsync(string text, CancellationToken token)
    {
        if (_lastRender is not { } last || last > QuickRender)
        {
            await Task.Delay(TypingPause, token);
            return;
        }
        await Task.Delay(ShortTypingPause, token);
        if (!await Task.Run(() => IsWellFormed(text), token)) await Task.Delay(TypingPause - ShortTypingPause, token);
    }

    private static bool IsWellFormed(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read()) { }
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    /// <summary>A render makes new elements. An answer with the same ones came from the view that was there, and says nothing about how long a render takes.</summary>
    private void NoteRenderTime(PreviewSnapshot snapshot, TimeSpan elapsed)
    {
        if (snapshot.Nodes.FirstOrDefault()?.Id is not { } root || root == _renderedRootId) return;
        _renderedRootId = root;
        _lastRender = elapsed;
    }

    private void CanvasChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(PreviewCanvasViewModel.PictureScale)) SharpenPicture();
    }

    /// <summary>Asks for a larger picture when the canvas shows the current one larger than it was drawn. A little larger is not visible.</summary>
    private void SharpenPicture()
    {
        if (_disposed || !IsCurrent || _pictureScale >= 1 || Canvas.PictureScale <= _pictureScale * 1.02) return;
        _sharpening?.Cancel();
        _sharpening?.Dispose();
        _sharpening = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        SharpenPictureAsync(_sharpening.Token).Forget(ReportFault);
    }

    private async Task SharpenPictureAsync(CancellationToken token)
    {
        var revision = _revision;
        try
        {
            await Task.Delay(ZoomPause, token);
            if (!Current(revision) || !IsCurrent) return;
            // Not cancelled once it is sent: the next zoom only needs a picture that is larger still.
            var picture = await _client.GetPictureAsync(new(revision, Canvas.PictureScale), _lifetime.Token);
            if (!Current(revision) || !IsCurrent || picture.Version != revision || picture.PictureScale <= _pictureScale
                || picture.PngBytes is not { Length: > 0 } bytes) return;
            _pictureScale = picture.PictureScale;
            SharperImage = bytes;
            SharpenPicture();
        }
        catch (OperationCanceledException) { }
    }
}
