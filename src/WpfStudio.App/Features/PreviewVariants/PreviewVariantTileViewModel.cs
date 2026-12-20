using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Wpf.PreviewVariants;

namespace WpfStudio.App.Features.PreviewVariants;

public enum PreviewVariantTileState { Waiting, Rendering, Done, Failed, NotRendered }

/// <summary>One tile of the grid: its caption, and its picture once rendered or why there is none.</summary>
public sealed partial class PreviewVariantTileViewModel(PreviewVariantTile tile) : ObservableObject
{
    public PreviewVariantTile Tile { get; } = tile;
    public string Caption => Tile.Caption;
    public string FileName => Tile.FileName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(StateText), nameof(IsFailed))]
    public partial PreviewVariantTileState State { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage))]
    public partial BitmapSource? Image { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial int PixelWidth { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial int PixelHeight { get; private set; }

    /// <summary>The picture as the preview wrote it, saved as it is by Save all as PNG….</summary>
    public byte[]? Png { get; private set; }
    public bool IsBusy => State == PreviewVariantTileState.Rendering;
    public bool IsFailed => State == PreviewVariantTileState.Failed;
    public bool HasImage => Image is not null;
    public string SizeText => PixelWidth == 0 ? "" : $"{PixelWidth} × {PixelHeight} px";

    public string StateText => State switch
    {
        PreviewVariantTileState.Waiting => "Waiting",
        PreviewVariantTileState.Rendering => "Rendering…",
        PreviewVariantTileState.Failed => Error ?? "The view could not be rendered.",
        PreviewVariantTileState.NotRendered => "Not rendered: cancelled",
        _ => "",
    };

    internal void Start() => State = PreviewVariantTileState.Rendering;

    internal void Succeed(byte[] png, BitmapSource image, int pixelWidth, int pixelHeight)
    {
        Png = png;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        Image = image;
        Error = null;
        State = PreviewVariantTileState.Done;
    }

    internal void Fail(string message)
    {
        Error = message;
        State = PreviewVariantTileState.Failed;
    }

    internal void Skip()
    {
        if (State is PreviewVariantTileState.Waiting or PreviewVariantTileState.Rendering) State = PreviewVariantTileState.NotRendered;
    }
}
