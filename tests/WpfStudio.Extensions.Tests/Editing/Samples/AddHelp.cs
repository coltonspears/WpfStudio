using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Knows the two ways to call a function that adds.
/// </summary>
[Export(typeof(ISignatureHelpSourceProvider))]
[Name("Add")]
[ContentType("text")]
internal sealed class AddHelp : ISignatureHelpSourceProvider
{
    /// <inheritdoc/>
    public ISignatureHelpSource TryCreateSignatureHelpSource(ITextBuffer textBuffer) => new Source(textBuffer);

    private sealed class Source(ITextBuffer buffer) : ISignatureHelpSource
    {
        public void AugmentSignatureHelpSession(ISignatureHelpSession session, IList<ISignature> signatures)
        {
            var span = buffer.CurrentSnapshot.CreateTrackingSpan(0, buffer.CurrentSnapshot.Length, SpanTrackingMode.EdgeInclusive);
            signatures.Add(new Way(span, "Add(int a)", ["int a"]));
            signatures.Add(new Way(span, "Add(int a, int b)", ["int a", "int b"]));
        }

        public ISignature? GetBestMatch(ISignatureHelpSession session) => session.Signatures.Count > 1 ? session.Signatures[1] : null;

        public void Dispose()
        {
            // It holds nothing.
        }
    }

    private sealed class Way : ISignature
    {
        public Way(ITrackingSpan span, string content, IReadOnlyList<string> parameters)
        {
            ApplicableToSpan = span;
            Content = content;
            Parameters = new ReadOnlyCollection<IParameter>([.. parameters.Select(parameter => new Part(this, parameter))]);
        }

        public event EventHandler<CurrentParameterChangedEventArgs>? CurrentParameterChanged
        {
            add
            {
                // It stays the same.
            }

            remove
            {
            }
        }

        public ITrackingSpan ApplicableToSpan { get; }

        public string Content { get; }

        public string PrettyPrintedContent => Content;

        public string Documentation => "Adds numbers.";

        public ReadOnlyCollection<IParameter> Parameters { get; }

        public IParameter CurrentParameter => Parameters[0];
    }

    private sealed class Part(Way way, string name) : IParameter
    {
        public ISignature Signature => way;

        public string Name => name;

        public string Documentation => "";

        public Span Locus => new(way.Content.IndexOf(name, StringComparison.Ordinal), name.Length);

        public Span PrettyPrintedLocus => Locus;
    }
}
