namespace EnvDTE;

/// <summary>
/// What is selected after inserting text.
/// </summary>
public enum vsInsertFlags
{
    vsInsertFlagsCollapseToEnd = 1,
    vsInsertFlagsCollapseToStart = 2,
    vsInsertFlagsContainNewText = 4,
    vsInsertFlagsInsertAtEnd = 8,
    vsInsertFlagsInsertAtStart = 16
}
