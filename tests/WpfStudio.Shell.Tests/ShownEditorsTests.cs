using CommunityToolkit.Mvvm.Messaging;
using ICSharpCode.AvalonEdit;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Extensions.Editors;
using WpfStudio.App.Features.Extensions.Ide;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Editing;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// How extensions come to the editors on the screen.
/// </summary>
public sealed class ShownEditorsTests
{
    [Fact]
    public async Task ExtensionsListenEvenWithoutAnEditor()
    {
        await using var context = new ShellTestContext();
        var (editors, guests) = Create(context);

        Assert.False(guests.IsValueCreated);
        editors.Begin();

        Assert.True(guests.IsValueCreated);
    }

    [Fact]
    public async Task EditorsFromBeforeAreLetInToo()
    {
        await using var context = new ShellTestContext();
        var (editors, guests) = Create(context);
        await context.Shell.OpenDocumentAsync(await context.CreateFileAsync("A.cs", "class A { }\r\n"));
        var file = context.Shell.Documents.Single();

        await OnStaAsync(() =>
        {
            var (early, late, gone) = (new TextEditor(), new TextEditor(), new TextEditor());
            editors.Show(gone, file).Dispose();
            var shown = editors.Show(early, file);
            Assert.False(guests.IsValueCreated);

            editors.Begin();
            editors.Show(late, file);
            Assert.Equal([early, late], guests.Value.Editors);

            shown.Dispose();
            Assert.Equal([late], guests.Value.Editors);
        });
    }

    private static (ShownEditors Editors, Lazy<RecordedGuests> Guests) Create(ShellTestContext context)
    {
        var guests = new Lazy<RecordedGuests>();
        var documents = new IdeDocuments(context.Shell, context.Services.GetRequiredService<IMessenger>());

        return (new ShownEditors(new Lazy<IEditorExtensions>(() => guests.Value), new Lazy<IIdeDocuments>(documents)), guests);
    }

    private static Task OnStaAsync(Action test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                test();
                completion.SetResult();
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return completion.Task;
    }

    private sealed class RecordedGuests : IEditorExtensions
    {
        public List<TextEditor> Editors { get; } = [];

        public IDisposable Attach(EditorSite site)
        {
            Editors.Add(site.Editor);

            return new Leaving(() => Editors.Remove(site.Editor));
        }
    }

    private sealed class Leaving(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
