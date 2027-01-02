using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// A way to make a call.
/// </summary>
/// <param name="Label">How it is written.</param>
/// <param name="Documentation">What it does.</param>
/// <param name="Parameters">Its parameters.</param>
/// <param name="ActiveParameter">The parameter at the place.</param>
internal sealed record SignatureEntry(string Label, JToken? Documentation, IReadOnlyList<ParameterEntry>? Parameters, int? ActiveParameter);
