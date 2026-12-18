namespace WpfStudio.Contracts;

/// <summary>The member refactorings that ask for choices before they change anything.</summary>
public static class MemberRefactoringKinds
{
    public const string Constructor = "Constructor";
    public const string Equality = "Equality";
    public const string Overrides = "Overrides";
    public const string ExtractInterface = "ExtractInterface";
    public const string PullUp = "PullUp";
}

/// <summary>The option toggles a member refactoring can carry.</summary>
public static class MemberRefactoringOptions
{
    /// <summary>Generate constructor: throw for null arguments of non-nullable reference types.</summary>
    public const string NullChecks = "NullChecks";
    /// <summary>Generate Equals and GetHashCode: implement <c>IEquatable&lt;T&gt;</c>.</summary>
    public const string Equatable = "Equatable";
    /// <summary>Generate Equals and GetHashCode: add <c>==</c> and <c>!=</c>.</summary>
    public const string Operators = "Operators";
    /// <summary>Extract interface: write the interface to a new file beside this one, rather than into this file.</summary>
    public const string NewFile = "NewFile";
    /// <summary>Pull members up to a class: declare methods and properties abstract there and override them here.</summary>
    public const string MakeAbstract = "MakeAbstract";
}

/// <summary>
/// The member refactorings at a caret. With <paramref name="QuickActionProbeMilliseconds"/> above zero the worker also checks,
/// within that time, whether Ctrl+. would offer any other fix or refactoring there, for the editor's light bulb.
/// </summary>
public sealed record MemberRefactoringsRequest(string Path, int Position, long Version, int QuickActionProbeMilliseconds = 0);

/// <summary>A member that can be chosen. <paramref name="Id"/> names it for the apply request; <paramref name="Kind"/> is Field, Property, Method, Indexer or Event.</summary>
public sealed record MemberChoice(string Id, string Name, string Kind, string Display, bool IsChecked);

/// <summary>An option toggle with its label as the form shows it.</summary>
public sealed record MemberOption(string Id, string Label, bool IsChecked, string? ToolTip = null);

/// <summary>A base class or interface declared in the solution that members can be pulled up to. <paramref name="Kind"/> is Class or Interface.</summary>
public sealed record MemberDestination(string Id, string Name, string Kind, string? Path);

/// <summary>
/// A member refactoring that applies at the caret: the type it works on, the members to choose from with their initial
/// state, the toggles, a suggested name when one is asked for, and the destinations of a pull-up.
/// </summary>
public sealed record MemberRefactoringOffer(string Kind, string Title, string TypeName, IReadOnlyList<MemberChoice> Members,
    IReadOnlyList<MemberOption> Options, string? SuggestedName = null, IReadOnlyList<MemberDestination>? Destinations = null, string? Note = null);

/// <summary>
/// <paramref name="HasQuickActions"/> is set only when the request asked for the probe and a member refactoring or another action
/// was found in time; <paramref name="HasFixes"/> when one of those fixes a diagnostic.
/// </summary>
public sealed record MemberRefactoringsResult(long Version, IReadOnlyList<MemberRefactoringOffer> Offers, bool HasQuickActions = false, bool HasFixes = false);

/// <summary>
/// The choices for one offer of <see cref="MemberRefactoringsResult"/>: the member ids, the option ids that are on, the name
/// (extract interface) and the destination id (pull members up). The worker computes the edits from the document as it is now.
/// </summary>
public sealed record ApplyMemberRefactoringRequest(string Path, int Position, long Version, string Kind, IReadOnlyList<string> Members,
    IReadOnlyList<string> Options, string? Name = null, string? Destination = null);
