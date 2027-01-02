namespace EnvDTE;

/// <summary>
/// The status bar.
/// </summary>
public interface StatusBar
{
    DTE DTE { get; }

    DTE Parent { get; }

    string Text { get; set; }

    void Clear();

    void Animate(bool On, object AnimationType);

    void Progress(bool InProgress, string Label = "", int AmountCompleted = 0, int Total = 0);

    void SetLineColumnCharacter(int Line, int Column, int Character);

    void Highlight(bool Highlight);
}
