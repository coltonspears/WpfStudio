namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Says where a margin goes.
/// </summary>
public sealed record TextViewMarginProviderConfiguration
{
    public TextViewMarginProviderConfiguration(ContainerMarginPlacement marginContainer)
    {
        MarginContainer = marginContainer;
    }

    public ContainerMarginPlacement MarginContainer { get; }

    public MarginPlacement[] Before { get; set; }

    public MarginPlacement[] After { get; set; }

    public double GridCellLength { get; set; } = 1;

    public TextViewMarginGridUnitType GridUnitType { get; set; }
}
