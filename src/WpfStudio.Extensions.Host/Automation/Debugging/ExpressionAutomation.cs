using EnvDTE;
using WpfStudio.Extensibility.Ide.Debugging;

namespace WpfStudio.Extensions.Host.Automation.Debugging;

/// <summary>
/// A value of the paused program.
/// </summary>
/// <param name="automation">The model.</param>
/// <param name="name">What was asked for.</param>
/// <param name="value">The value, or null when there is none.</param>
internal sealed class ExpressionAutomation(IAutomation automation, string name, IdeValue? value) : AutomationObject(automation)
{
    private readonly Lazy<Expressions> _members = new(() => CreateAll(
        automation,
        value is null ? null : UiWait.For(() => automation.Ide.Debugger.ReadMembersAsync(value.Reference))));

    public EnvDTE.Debugger Parent => DTE.Debugger;

    public string Name => name;

    public string Type => value?.Type ?? "";

    public string Value => value?.Value ?? "";

    public bool IsValidValue => value is not null;

    public Expressions DataMembers => _members.Value;

    /// <summary>
    /// Creates the object for a value.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="name">What was asked for.</param>
    /// <param name="value">The value, or null when there is none.</param>
    public static Expression Create(IAutomation automation, string name, IdeValue? value) => PartialObject.Of<Expression>(new ExpressionAutomation(automation, name, value));

    /// <summary>
    /// Creates the collection for values.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="values">The values.</param>
    public static Expressions CreateAll(IAutomation automation, IReadOnlyList<IdeValue>? values) =>
        PartialObject.Of<Expressions>(new FixedList<Expression>(automation, [.. (values ?? []).Select(value => Create(automation, value.Name, value))], item => item.Name));
}
