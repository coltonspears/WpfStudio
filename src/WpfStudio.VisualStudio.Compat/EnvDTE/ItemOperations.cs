namespace EnvDTE;

/// <summary>
/// Common jobs with files.
/// </summary>
public interface ItemOperations
{
    DTE DTE { get; }

    DTE Parent { get; }

    Window OpenFile(string FileName, string ViewKind = "{FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF}");

    Window NewFile(string Item = @"General\Text File", string Name = "", string ViewKind = "{FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF}");

    bool IsFileOpen(string FileName, string ViewKind = "{FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF}");

    ProjectItem AddExistingItem(string FileName);

    ProjectItem AddNewItem(string Item = @"General\Text File", string Name = "");

    Window Navigate(string URL = "", vsNavigateOptions Options = vsNavigateOptions.vsNavigateOptionsDefault);
}
