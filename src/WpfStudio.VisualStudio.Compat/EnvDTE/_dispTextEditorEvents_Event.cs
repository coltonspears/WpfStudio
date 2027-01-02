namespace EnvDTE;

/// <summary>
/// Tells about changed text.
/// </summary>
public interface _dispTextEditorEvents_Event
{
    event _dispTextEditorEvents_LineChangedEventHandler LineChanged;
}
