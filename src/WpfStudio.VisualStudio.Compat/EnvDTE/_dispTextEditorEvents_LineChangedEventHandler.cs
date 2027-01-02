namespace EnvDTE;

/// <summary>
/// Hears about changed text.
/// </summary>
public delegate void _dispTextEditorEvents_LineChangedEventHandler(TextPoint StartPoint, TextPoint EndPoint, int Hint);
