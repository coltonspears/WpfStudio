using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text.BraceCompletion;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Closes round brackets in plain text.
/// </summary>
[Export(typeof(IBraceCompletionDefaultProvider))]
[BracePair('(', ')')]
[ContentType("text")]
internal sealed class RoundPair : IBraceCompletionDefaultProvider;
