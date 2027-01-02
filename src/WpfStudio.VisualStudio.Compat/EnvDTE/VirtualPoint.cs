namespace EnvDTE;

/// <summary>
/// A place in text that stays with the text around it.
/// </summary>
public interface VirtualPoint : TextPoint
{
    new DTE DTE { get; }

    new TextDocument Parent { get; }

    new int Line { get; }

    new int LineCharOffset { get; }

    new int AbsoluteCharOffset { get; }

    new int DisplayColumn { get; }

    new bool AtEndOfDocument { get; }

    new bool AtStartOfDocument { get; }

    new bool AtEndOfLine { get; }

    new bool AtStartOfLine { get; }

    new int LineLength { get; }

    new bool EqualTo(TextPoint Point);

    new bool LessThan(TextPoint Point);

    new bool GreaterThan(TextPoint Point);

    new bool TryToShow(vsPaneShowHow How = vsPaneShowHow.vsPaneShowCentered, object PointOrCount = null);

    new EditPoint CreateEditPoint();

    int VirtualCharOffset { get; }

    int VirtualDisplayColumn { get; }
}
