namespace WpfStudio.Core.Wpf.HotReload;

/// <summary>What a comparison of two versions of one XAML file found.</summary>
public enum XamlHotReloadState
{
    /// <summary>Both versions parse and nothing that can be applied live differs.</summary>
    NoChanges,
    /// <summary>At least one change can be applied to the running elements.</summary>
    Ready,
    /// <summary>The new text does not parse yet, typically halfway through typing. Nothing is applied and nothing is reported as an error.</summary>
    NotReady,
}

public enum XamlLiveChangeKind
{
    /// <summary>Set the property to <see cref="XamlLiveChange.Value"/>, text the property's type converter reads.</summary>
    Set,
    /// <summary>Set the property to null (<c>{x:Null}</c>).</summary>
    SetNull,
    /// <summary>The attribute was removed: clear the local value.</summary>
    Clear,
    /// <summary>The text is back to what the running application was started with: restore the property as it was at start.</summary>
    Reset,
}

/// <summary>
/// One property of one element that can change in the running application without a restart.
/// <paramref name="Element"/> is the element's index, in document order, in the text the comparison is anchored to: the old text of
/// <see cref="XamlHotReloadDiff.Compare"/>, or the text the application was started with for <see cref="XamlHotReloadDocument"/>.
/// <paramref name="Property"/> is spelled as the inspector names properties: <c>Margin</c> for the element's own, <c>Grid.Row</c> for attached ones.
/// <paramref name="Line"/> and <paramref name="Column"/> place the element in the new text, for messages.
/// </summary>
public sealed record XamlLiveChange(int Element, string ElementType, string? ElementName, string Property, XamlLiveChangeKind Kind, string? Value, int Line, int Column)
{
    /// <summary>A short description for the Output line, such as <c>Margin = "4,2" on Button "Save"</c>.</summary>
    public string Describe()
    {
        string target = ElementName is { Length: > 0 } name ? $"{ElementType} \"{name}\"" : ElementType;
        return Kind switch
        {
            XamlLiveChangeKind.Set => $"{Property} = \"{Value}\" on {target}",
            XamlLiveChangeKind.SetNull => $"{Property} = {{x:Null}} on {target}",
            XamlLiveChangeKind.Clear => $"{Property} cleared on {target}",
            _ => $"{Property} restored on {target}",
        };
    }
}

/// <summary>A change that the running application can only show after a restart, with a one-line reason and its place in the new text.</summary>
public sealed record XamlRestartReason(string Reason, int Line, int Column);

/// <summary>
/// The outcome of a comparison. <paramref name="Work"/> counts the elements, attributes and alignment steps it took, so that tests can hold
/// the cost to the size of the file without timing it.
/// </summary>
public sealed record XamlHotReloadResult(XamlHotReloadState State, IReadOnlyList<XamlLiveChange> Changes, IReadOnlyList<XamlRestartReason> RestartReasons,
    long Work, string? Status = null)
{
    public static XamlHotReloadResult NotReady(string status, long work = 0) => new(XamlHotReloadState.NotReady, [], [], work, status);
}
