using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// A parameter of a call.
/// </summary>
/// <param name="Label">Its text, or where that is in the signature.</param>
/// <param name="Documentation">What it is for.</param>
internal sealed record ParameterEntry(JToken? Label, JToken? Documentation);
