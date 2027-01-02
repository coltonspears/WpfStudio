namespace WpfStudio.Extensibility.Ide;

/// <summary>
/// Sent on the UI thread when the window starts to do something else.
/// </summary>
/// <param name="State">What it does now.</param>
public sealed record IdeStateChangedMessage(IdeState State);
