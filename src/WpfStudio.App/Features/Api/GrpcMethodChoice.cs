namespace WpfStudio.App.Features.Api;

/// <summary>
/// A method in the Method box: <c>GetOrder (unary)</c>, and whether it can be called.
/// </summary>
public sealed record GrpcMethodChoice(string Name, string Label, bool CanCall, string CannotCallReason)
{
    /// <inheritdoc/>
    public override string ToString() => Label;
}
