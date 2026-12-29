namespace WpfStudio.App.Controls.Editor;

/// <summary>What of a file is folded.</summary>
public enum FoldScope
{
    Nothing,

    /// <summary>The bodies of members: what is left is an overview of what the file declares.</summary>
    Bodies,
    Everything
}
