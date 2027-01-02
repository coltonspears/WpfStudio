namespace Microsoft.VisualStudio.Extensibility;

/// <summary>
/// Marks what Visual Studio's build tools read. WpfStudio reads it from the loaded class.
/// </summary>
[AttributeUsage(AttributeTargets.All)]
public sealed class CompileTimeEvaluationAttribute : Attribute;
