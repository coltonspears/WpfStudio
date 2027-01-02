namespace Microsoft.VisualStudio.RpcContracts.Documents;

/// <summary>
/// What happens to unsaved text when a file is closed.
/// </summary>
public enum SaveDocumentOption
{
    NoSave = 0,
    SaveIfDirty = 1,
    PromptSave = 2
}
