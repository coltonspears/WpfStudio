namespace WpfStudio.Contracts;

/// <summary>The method, constructor, delegate, indexer or local function at <paramref name="Position"/>: its declaration or a call to it.</summary>
public sealed record ChangeSignatureRequest(string Path, int Position, long Version);

/// <summary>
/// A parameter as its declaration writes it. <paramref name="Modifiers"/> are the words before the type, such as <c>ref</c>,
/// <c>out</c>, <c>params</c> or <c>this</c>; <paramref name="DefaultValue"/> is the text after <c>=</c>, null when there is none.
/// </summary>
public sealed record ChangeSignatureParameter(string Name, string Type, string Modifiers, string? DefaultValue, bool IsParams, bool IsThis);

/// <summary>
/// What the change signature form shows. <paramref name="Prefix"/> is the declaration up to its parameter list, such as
/// <c>public void Save</c>, and <paramref name="Open"/>/<paramref name="Close"/> the brackets around the list. <paramref name="CallSites"/>
/// counts the calls that change with it and <paramref name="Files"/> the files they are in; <paramref name="RelatedMembers"/> are
/// the overrides, implementations and base declarations that change together with this one. <paramref name="TypeNames"/> are the
/// types in scope at the declaration, for the type of a new parameter.
/// </summary>
public sealed record ChangeSignatureInfo(long Version, string Kind, string Name, string Prefix, string Open, string Close,
    IReadOnlyList<ChangeSignatureParameter> Parameters, int CallSites, int Files, IReadOnlyList<string> RelatedMembers, IReadOnlyList<string> TypeNames);

/// <summary>
/// One parameter of the new list, in its new place. <paramref name="Original"/> is its index in the current list, or null for a
/// new parameter. A parameter left out of the list is removed. A new parameter has a <paramref name="Type"/>; its
/// <paramref name="DefaultValue"/>, when set, is written in the declaration, and <paramref name="CallSiteValue"/> is written at every
/// call. A new parameter with a default value and no call-site value leaves the calls as they are. <paramref name="Named"/> passes the
/// value as <c>name: value</c>.
/// </summary>
public sealed record ChangeSignatureParameterEdit(int? Original, string Name, string? Type = null, string? DefaultValue = null, string? CallSiteValue = null, bool Named = false);

/// <summary>The new parameter list for the member at <paramref name="Position"/>, which <see cref="ChangeSignatureInfo"/> described.</summary>
public sealed record ChangeSignatureApplyRequest(string Path, int Position, long Version, IReadOnlyList<ChangeSignatureParameterEdit> Parameters);

/// <summary>
/// A member refactoring at a caret (<paramref name="Length"/> 0) or a selection. <paramref name="Name"/> is the name of the parameter
/// <see cref="MemberRefactoringKinds.IntroduceParameter"/> adds; null lets the worker choose one.
/// </summary>
public sealed record MemberRefactoringRequest(string Path, long Version, string Kind, int Start, int Length = 0, string? Name = null);

/// <summary>The names of the member refactorings, as <see cref="MemberRefactoringRequest.Kind"/> carries them.</summary>
public static class MemberRefactoringKinds
{
    public const string ExpressionBody = "ExpressionBody";
    public const string BlockBody = "BlockBody";
    public const string InvertIf = "InvertIf";
    public const string IntroduceParameter = "IntroduceParameter";
}
