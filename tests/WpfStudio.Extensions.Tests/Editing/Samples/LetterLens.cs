using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.CodeLens;
using Microsoft.VisualStudio.Language.CodeLens.Remoting;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// Says how many letters methods have, built with an SDK that tells where a declaration is. It counts in the other part of the extension.
/// </summary>
/// <param name="callbacks">Reaches the other part.</param>
[Export(typeof(IAsyncCodeLensDataPointProvider))]
[Name("Letters")]
[ContentType("CSharp")]
[method: ImportingConstructor]
internal sealed class LetterLens(Lazy<ICodeLensCallbackService> callbacks) : IAsyncCodeLensDataPointProvider
{
    /// <summary>
    /// The one that was made last.
    /// </summary>
    public static LetterPoint? Last { get; private set; }

    /// <inheritdoc/>
    public Task<bool> CanCreateDataPointAsync(CodeLensDescriptor descriptor, CodeLensDescriptorContext descriptorContext, CancellationToken token = default) =>
        Task.FromResult(descriptor.Kind == Microsoft.VisualStudio.Language.Intellisense.CodeElementKinds.Method);

    /// <inheritdoc/>
    public Task<IAsyncCodeLensDataPoint?> CreateDataPointAsync(CodeLensDescriptor descriptor, CodeLensDescriptorContext descriptorContext, CancellationToken token = default)
    {
        Last = new LetterPoint(descriptor, this, callbacks.Value);

        return Task.FromResult<IAsyncCodeLensDataPoint?>(Last);
    }

    /// <summary>
    /// What it says about one method.
    /// </summary>
    /// <param name="descriptor">The method.</param>
    /// <param name="provider">The extension.</param>
    /// <param name="callbacks">Reaches the other part.</param>
    internal sealed class LetterPoint(CodeLensDescriptor descriptor, LetterLens provider, ICodeLensCallbackService callbacks) : IAsyncCodeLensDataPoint, IDisposable
    {
        /// <inheritdoc/>
        public event AsyncEventHandler? InvalidatedAsync;

        /// <inheritdoc/>
        public CodeLensDescriptor Descriptor => descriptor;

        /// <summary>
        /// How often it was asked.
        /// </summary>
        public int Asked { get; private set; }

        /// <summary>
        /// Whether nobody wants it any more.
        /// </summary>
        public bool IsGone { get; private set; }

        /// <inheritdoc/>
        public async Task<CodeLensDataPointDescriptor?> GetDataAsync(CodeLensDescriptorContext descriptorContext, CancellationToken token = default)
        {
            Asked++;
            var count = await callbacks.InvokeAsync<int>(provider, nameof(LetterCounter.CountLetters), [descriptor.ElementDescription], token);

            return new CodeLensDataPointDescriptor
            {
                Description = $"{count} letters",
                TooltipText = $"{descriptor.ElementDescription} at {descriptorContext.ApplicableSpan?.Start}"
            };
        }

        /// <inheritdoc/>
        public Task<CodeLensDetailsDescriptor?> GetDetailsAsync(CodeLensDescriptorContext descriptorContext, CancellationToken token = default) => Task.FromResult<CodeLensDetailsDescriptor?>(new CodeLensDetailsDescriptor
        {
            Headers = [new() { UniqueName = "id", IsVisible = false }, new() { UniqueName = "name", DisplayName = "Name", Width = 0.5 }],
            Entries =
            [
                new()
                {
                    Fields = [new() { Text = "1" }, new() { Text = descriptor.ElementDescription }],
                    NavigationCommand = new() { CommandName = "File.SaveAll" },
                    NavigationCommandArgs = ["x"]
                }
            ],
            CustomData = ["More"]
        });

        /// <summary>
        /// Has it asked again.
        /// </summary>
        public Task InvalidateAsync() => InvalidatedAsync.InvokeAsync(this, EventArgs.Empty);

        /// <inheritdoc/>
        public void Dispose() => IsGone = true;
    }
}
