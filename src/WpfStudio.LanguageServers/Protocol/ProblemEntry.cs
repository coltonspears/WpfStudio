using Newtonsoft.Json.Linq;

namespace WpfStudio.LanguageServers.Protocol;

/// <summary>
/// A problem.
/// </summary>
/// <param name="Range">Where it is.</param>
/// <param name="Severity">1 for an error, 2 for a warning, 3 for information and 4 for a hint.</param>
/// <param name="Code">Its code, which can be a number.</param>
/// <param name="CodeDescription">Where more is said about the code.</param>
/// <param name="Source">Who found it.</param>
/// <param name="Message">What is wrong.</param>
internal sealed record ProblemEntry(CodeRange Range, int? Severity, JToken? Code, CodeDescription? CodeDescription, string? Source, string Message);
