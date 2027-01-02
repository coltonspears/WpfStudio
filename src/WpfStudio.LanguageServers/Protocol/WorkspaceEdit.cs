using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// Changes of several files, in one of the two forms that the protocol has for it.
/// </summary>
/// <param name="Changes">The changes of each file.</param>
/// <param name="DocumentChanges">The changes of each file with its version, and files to make, rename and delete.</param>
internal sealed record WorkspaceEdit(Dictionary<string, IReadOnlyList<TextEdit>>? Changes, IReadOnlyList<JObject>? DocumentChanges);
