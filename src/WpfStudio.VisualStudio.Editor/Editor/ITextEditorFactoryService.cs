using System;
using System.Collections.Generic;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// Makes editors.
/// </summary>
public interface ITextEditorFactoryService
{
    /// <summary>
    /// No role.
    /// </summary>
    ITextViewRoleSet NoRoles { get; }

    /// <summary>
    /// Every role that the editor knows.
    /// </summary>
    ITextViewRoleSet AllPredefinedRoles { get; }

    /// <summary>
    /// The roles of an editor for which none were given.
    /// </summary>
    ITextViewRoleSet DefaultRoles { get; }

    /// <summary>
    /// An editor has been made.
    /// </summary>
    event EventHandler<TextViewCreatedEventArgs> TextViewCreated;

    /// <summary>
    /// Makes an editor.
    /// </summary>
    [Support(ApiSupport.Partial, "The editor has to show the same text that is typed into, without anything left out or put in.")]
    IWpfTextView CreateTextView(ITextViewModel viewModel, ITextViewRoleSet roles, IEditorOptions parentOptions);

    /// <summary>
    /// Makes an editor.
    /// </summary>
    IWpfTextView CreateTextView(ITextDataModel dataModel, ITextViewRoleSet roles, IEditorOptions parentOptions);

    /// <summary>
    /// Makes an editor.
    /// </summary>
    IWpfTextView CreateTextView(ITextBuffer textBuffer, ITextViewRoleSet roles, IEditorOptions parentOptions);

    /// <summary>
    /// Makes an editor.
    /// </summary>
    IWpfTextView CreateTextView(ITextBuffer textBuffer, ITextViewRoleSet roles);

    /// <summary>
    /// Makes an editor.
    /// </summary>
    IWpfTextView CreateTextView(ITextBuffer textBuffer);

    /// <summary>
    /// Makes an editor for a new text.
    /// </summary>
    IWpfTextView CreateTextView();

    /// <summary>
    /// Puts margins around an editor.
    /// </summary>
    IWpfTextViewHost CreateTextViewHost(IWpfTextView wpfTextView, bool setFocus);

    /// <summary>
    /// Makes a set of roles.
    /// </summary>
    ITextViewRoleSet CreateTextViewRoleSet(IEnumerable<string> roles);

    /// <summary>
    /// Makes a set of roles.
    /// </summary>
    ITextViewRoleSet CreateTextViewRoleSet(params string[] roles);
}
