namespace Microsoft.VisualStudio.Extensibility.Editor;

/// <summary>
/// Something that can be changed.
/// </summary>
/// <typeparam name="TEditor">What changes it.</typeparam>
public interface IEditable<TEditor>
{
    TEditor AsEditable(IEditBatch batch);
}
