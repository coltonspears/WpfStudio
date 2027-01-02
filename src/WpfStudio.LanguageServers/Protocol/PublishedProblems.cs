using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// Every problem of a file.
/// </summary>
/// <param name="Uri">The file.</param>
/// <param name="Diagnostics">The problems as they came, because the server wants them back that way when it is asked for corrections.</param>
internal sealed record PublishedProblems(string Uri, IReadOnlyList<JObject>? Diagnostics);
