using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using WpfStudio.App.Controls.Editor.Help;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Contracts.Diagnostics;
using WpfStudio.Core.Text;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.App.Controls.Editor;

/// <summary>The completion popup and signature help, and accepting an entry whose edit arrives asynchronously.</summary>
internal sealed class EditorCompletion(EditorSurface owner, EditorTyping typing, EditorSignatureHelp signature)
{
    private const double WindowHeight = 312;
    private readonly CompletionInputQueue<(EditorViewModel ViewModel, TextDocument Document)> _input = new(TimeSpan.FromSeconds(5));
    private CompletionWindow? _window;
    private CancellationTokenSource? _request;
    private CancellationTokenSource? _details;
    private ICompletionData? _unconfirmed;
    private int _openedAt;

    public bool IsWindowOpen => _window != null;
    public bool IsPending => _input.IsPending;
    private EditorSurface Surface => owner;

    public void OnTextEntered(object? sender, TextCompositionEventArgs e) => Typed(e.Text);

    /// <summary>What follows a typed character: signature help inside a call, and the completion list as a name begins.</summary>
    private void Typed(string text)
    {
        if (_input.IsReplaying || _input.IsPending) return;
        if (text is ";" or "}") owner.FormatTyped();
        // Once open, signature help follows the caret by itself, including out of the call.
        if (text is "(" or "," || BeginsSignatures(text))
        {
            signature.Trigger();
        }

        if (_window != null || text.Length != 1 || owner.ViewModel is not { } vm) return;
        // A dot always lists members. XAML also lists after < and {; names list as they are typed unless that is turned off.
        bool opens = text[0] == '.' || vm.IsXaml && text[0] is '<' or '{'
            || (char.IsLetter(text[0]) || text[0] == '_') && vm.Preferences?.CompleteWhileTyping != false
            || vm.CodeHelp?.BeginsList(owner.PlaceAt(owner.CaretOffset), text[0]) == true;
        if (opens)
        {
            Observe(ShowCompletionAsync(text[0]));
        }
    }

    public void OnTextEntering(object? sender, TextCompositionEventArgs args)
    {
        if (_input.Queue(args.Text)) { args.Handled = true; return; }
        if (!_input.IsReplaying && _window != null && args.Text.Length > 0 && !char.IsLetterOrDigit(args.Text[0]) && args.Text[0] != '_')
        {
            if (_window.CompletionList.SelectedItem is OfferedRow offered)
            {
                EndEntry(_window, offered, args);
            }
            else if (IsUnconfirmed(_window))
            {
                _window.Close();
            }
            else _window.CompletionList.RequestInsertion(args);
        }
        if (args.Handled || !typing.TryApply(_input.IsReplaying ? owner.AttachedModel : owner.ViewModel, args.Text)) return;
        args.Handled = true;
        // The editor only announces text it inserted itself, so a character typed as part of a planned edit is announced here.
        Typed(args.Text);
    }

    private bool BeginsSignatures(string text) =>
        text.Length == 1 && owner.ViewModel?.CodeHelp?.BeginsSignatures(owner.PlaceAt(owner.CaretOffset), text[0]) == true;

    // An extension says itself which characters take its entry. Others go on with it, as "-" does in "background-color", or end the list.
    private void EndEntry(CompletionWindow window, OfferedRow selected, TextCompositionEventArgs args)
    {
        var typed = TypedInto(window) + args.Text;
        if (window.CompletionList.CompletionData.Any(data => data.Text.Contains(typed, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        if (!IsUnconfirmed(window) && selected.Item.IsTakenBy(args.Text[0]))
        {
            window.CompletionList.RequestInsertion(args);
        }
        else
        {
            window.Close();
        }
    }

    public void OnPreviewExecuted(object sender, ExecutedRoutedEventArgs args)
    {
        if (_input.Queue(args.Command, args.Parameter)) args.Handled = true;
    }

    public void Show()
    {
        if (owner.ViewModel?.CodeHelp?.TryRun(owner.ViewModel.State.Path, CodeCommand.Complete) != true)
        {
            Observe(ShowCompletionAsync());
        }
    }

    /// <summary>
    /// Opens the list without asking extensions whether they have another one.
    /// </summary>
    public void ShowOwn() => Observe(ShowCompletionAsync());

    public void CloseWindow() => _window?.Close();

    // The popup opens with an entry selected, so its details show and Tab or Enter can take it. Punctuation cannot until
    // more has been typed: "x.)" should still type ")".
    private bool IsUnconfirmed(CompletionWindow window) =>
        _unconfirmed is not null && ReferenceEquals(window.CompletionList.SelectedItem, _unconfirmed) && owner.CaretOffset == _openedAt;

    // Takes the model now: the dependency property cannot be read from the thread a fault may arrive on.
    private void Observe(Task request) => request.Forget(owner.ViewModel is { } vm ? vm.ReportFault : null);

    public void CancelRequest() { _request?.Cancel(); _request?.Dispose(); _request = null; }

    private async Task ShowCompletionAsync(char? typedCharacter = null)
    {
        if (owner.ViewModel == null || owner.IsReadOnly || _input.IsPending) return;
        long asked = PerfMonitor.Now;
        CancelRequest(); _request = new();
        var token = _request.Token; var vm = owner.ViewModel; var version = vm.State.Version; var caret = owner.CaretOffset;
        long contextRevision = vm.XamlContextRevision;
        var offered = OfferedEntries.None;
        var isShown = false;
        using var request = OfferRequest.Begin(vm.CodeHelp, owner.PlaceAt(caret), typedCharacter, token);
        try
        {
            var result = await vm.CompleteAsync(caret, token);
            var hasOwn = HasEntries(vm, result, caret);
            offered = await request.FinishAsync(hasOwn ? result.Start : null);
            if (token.IsCancellationRequested || vm != owner.ViewModel || version != vm.State.Version || caret != owner.CaretOffset
                || !hasOwn && offered.Items.Count == 0 || !owner.IsKeyboardFocusWithin
                || vm.IsXaml && contextRevision != vm.XamlContextRevision)
            {
                return;
            }

            _window?.Close();
            var end = hasOwn && vm.State.Extension != ".xaml" ? caret : Math.Clamp(hasOwn ? result.Start + result.Length : offered.End, caret, owner.Document.TextLength);
            var window = new CompletionWindow(owner.TextArea)
            {
                StartOffset = hasOwn ? result.Start : offered.Start,
                EndOffset = end,
                CloseWhenCaretAtBeginning = true,
                MaxHeight = WindowHeight
            };
            if (hasOwn)
            {
                Fill(window.CompletionList, vm, result, contextRevision);
            }

            Fill(window.CompletionList, offered);
            var list = window.CompletionList;
            if (owner.TryFindResource("CodeCompletionList") is Style rows) list.Style = rows;
            window.Width = CompletionRow.WidthFor(list.CompletionData.OfType<CompletionRow>().ToArray());
            window.SourceInitialized += (_, _) => { if (owner.TryFindResource(Palette.ResourceKey) is Palette palette) WindowChromeService.ApplyFrame(window, palette); };
            // More matched than one reply carries. What is typed next narrows it, so the list is asked for again with that.
            bool incomplete = result.Incomplete || offered.IsCut;
            void FollowTyping(object? sender, EventArgs args)
            {
                CompletionLabel.SetQuery(window, TypedInto(window));
                if (incomplete)
                {
                    Observe(RefillAsync(window, contextRevision, offered.IsCut, more => incomplete = more));
                }
            }
            owner.TextArea.Caret.PositionChanged += FollowTyping;
            window.Closed += (_, _) =>
            {
                owner.TextArea.Caret.PositionChanged -= FollowTyping;
                if (_window == window) { _window = null; CancelDetails(); }
                // The list closes before it puts in the entry that was taken, and that one still counts.
                _ = owner.Dispatcher.BeginInvoke(offered.Drop);
            };
            _ = new CompletionDetails(window);
            _window = window; window.Show();
            isShown = true;
            offered.Show(new ShownList(window));
            string typed = TypedInto(window);
            CompletionLabel.SetQuery(window, typed);
            var recommended = list.CompletionData.OfType<StudioCompletion>().FirstOrDefault(data => data.IsRecommended);
            if (recommended is null && typed.Length > 0) list.SelectItem(typed);
            list.SelectedItem = recommended ?? list.SelectedItem ?? list.CompletionData.OfType<OfferedRow>().FirstOrDefault(row => row.Item.IsPreferred) ?? list.CompletionData.FirstOrDefault();
            _unconfirmed = list.SelectedItem;
            _openedAt = caret;
            // What the person waited: synchronizing the buffer, the worker's answer, ranking, and building the list.
            vm.Performance?.RecordSince(PerfAreas.Completion, vm.IsXaml ? "XAML list, asked to shown" : "C# list, asked to shown", asked);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (vm == owner.ViewModel) vm.LanguageStatus = ex.Message; }
        finally
        {
            if (!isShown)
            {
                offered.Drop();
            }
        }
    }

    private void Fill(CompletionList list, OfferedEntries offered)
    {
        foreach (var item in offered.Items)
        {
            list.CompletionData.Add(new OfferedRow(owner, item, (segment, typed) => Accept(item, segment, typed), owner.ViewModel is { } file ? file.ReportFault : null));
        }
    }

    private static IReadOnlyList<PostfixTemplate> Templates(EditorViewModel vm, CompletionResult result) => vm.Preferences?.PostfixTemplates != false ? result.Postfix?.Items ?? [] : [];

    /// <summary>Whether a list would show anything. Once <c>orders.foreach</c> is typed out no member matches any more, but the template does.</summary>
    private bool HasEntries(EditorViewModel vm, CompletionResult result, int caret)
    {
        if (result.Items.Count > 0) return true;
        var typed = result.Start < caret ? owner.Document.GetText(result.Start, caret - result.Start) : "";
        return Templates(vm, result).Any(template => template.Name.Contains(typed, StringComparison.OrdinalIgnoreCase));
    }

    private void Fill(CompletionList list, EditorViewModel vm, CompletionResult result, long contextRevision)
    {
        var templates = Templates(vm, result);
        var named = templates.Select(template => template.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var item in result.Items)
            // Roslyn offers a few of the same templates itself, but as plain text whose names cannot be tabbed through and changed.
            if (!(named.Contains(item.DisplayText) && item.Tags.Contains("Snippet"))) list.CompletionData.Add(new StudioCompletion(this, item, result.Version, contextRevision));
        // C# snippets join the list outside member access, as in Visual Studio; Tab or Enter expands them.
        if (vm.IsCSharp && (result.Start == 0 || owner.Document.GetCharAt(result.Start - 1) != '.'))
            foreach (var snippet in SnippetCatalog.For(".cs").Where(snippet => snippet.Shortcut.Length > 0)) list.CompletionData.Add(new SnippetCompletion(owner, snippet));
        // After a dot, what the expression before it can be wrapped in follows its members.
        foreach (var template in templates) list.CompletionData.Add(new PostfixCompletion(owner, template, result.Start - result.Postfix!.Start));
    }

    /// <summary>Replaces the entries of an open list whose first reply was cut short, now that more of the name is typed.</summary>
    /// <param name="asksExtensions">Whether extensions have more as well. Otherwise the entries they have given stay.</param>
    private async Task RefillAsync(CompletionWindow window, long contextRevision, bool asksExtensions, Action<bool> stillIncomplete)
    {
        if (owner.ViewModel is not { } vm || _window != window || owner.CaretOffset <= window.StartOffset) return;
        CancelRequest(); _request = new();
        var token = _request.Token;
        try
        {
            // The caret moves before the buffer reaches the model, and fast typing should ask once.
            await Task.Delay(30, token);
            int caret = owner.CaretOffset;
            long version = vm.State.Version;
            using var request = OfferRequest.Begin(asksExtensions ? vm.CodeHelp : null, owner.PlaceAt(caret), null, token);
            var result = await vm.CompleteAsync(caret, token);
            var offered = await request.FinishAsync(window.StartOffset);
            var hasOwn = result.Start == window.StartOffset && result.Items.Count > 0;
            if (token.IsCancellationRequested || _window != window || vm != owner.ViewModel || version != vm.State.Version || caret != owner.CaretOffset
                || !hasOwn && offered.Items.Count == 0 || vm.IsXaml && contextRevision != vm.XamlContextRevision) return;
            var list = window.CompletionList;
            var kept = asksExtensions ? [] : list.CompletionData.OfType<OfferedRow>().ToList();
            list.CompletionData.Clear();
            if (hasOwn)
            {
                Fill(list, vm, result, contextRevision);
            }

            Fill(list, offered);
            kept.ForEach(list.CompletionData.Add);
            stillIncomplete(result.Incomplete || offered.IsCut);
            // The list narrows what it last showed when the typed text only grew, so start it from every new entry.
            list.SelectItem("");
            list.SelectItem(TypedInto(window));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (vm == owner.ViewModel) vm.LanguageStatus = ex.Message; }
    }

    private string TypedInto(CompletionWindow window)
    {
        int caret = owner.CaretOffset;
        return caret > window.StartOffset && caret <= owner.Document.TextLength ? owner.Document.GetText(window.StartOffset, caret - window.StartOffset) : "";
    }

    private void CancelDetails() { _details?.Cancel(); _details?.Dispose(); _details = null; }

    private async Task DescribeAsync(CompletionDetailsCard card, CompletionEntry entry, long version)
    {
        CancelDetails();
        if (owner.ViewModel is not { IsCSharp: true } vm) return;
        _details = new();
        var token = _details.Token;
        try
        {
            var info = await vm.CompletionDetailsAsync(entry, version, token);
            if (token.IsCancellationRequested || info is null) return;
            card.Show(info);
            card.IsDescribed = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!token.IsCancellationRequested && vm == owner.ViewModel) vm.LanguageStatus = ex.Message; }
    }

    private Task AcceptCompletionAsync(CompletionEntry entry, long version, long contextRevision, ISegment segment, EventArgs insertionRequest)
    {
        if (owner.ViewModel is not { } vm) return Task.CompletedTask;
        string? punctuation = insertionRequest is TextCompositionEventArgs textInput ? textInput.Text : null;
        if (insertionRequest is TextCompositionEventArgs textArgs) textArgs.Handled = true;
        int start = segment.Offset, length = segment.Length;
        return CommitAsync(async token =>
        {
            if (vm.IsXaml) return (vm.State.Version, vm.XamlCompletionEdit(entry, start, length, contextRevision));
            if (vm.State.Extension != ".cs") return (vm.State.Version, new TextEdit(start, length, entry.InsertText));
            if (version != vm.State.Version)
            {
                var current = await vm.CompleteAsync(owner.CaretOffset, token);
                entry = current.Items.FirstOrDefault(item => item.DisplayText == entry.DisplayText)
                    ?? throw new InvalidOperationException("Completion changed. Typed input was kept; request completion again.");
                version = current.Version;
            }
            var edit = await vm.CompletionEditAsync(entry, version, token)
                ?? throw new InvalidOperationException("Completion is no longer available. Typed input was kept.");
            return (version, edit);
        }, punctuation);
    }

    /// <summary>
    /// Puts an extension's entry into the text.
    /// </summary>
    /// <param name="item">The entry.</param>
    /// <param name="segment">What it replaces.</param>
    /// <param name="typed">The character that took it. Null for Tab, Enter and a click.</param>
    private void Accept(ICompletionItem item, ISegment segment, string? typed)
    {
        int start = segment.Offset, length = segment.Length;
        Observe(CommitAsync(
            async token =>
            {
                var change = await item.AcceptAsync(start, length, typed?[0], token);

                // The extension has seen the text as it is, so there is no version to compare.
                return new CommittedEdits(null, [.. change.Edits.Select(edit => new TextEdit(edit.Start, edit.Length, edit.Text))], change.HasTypedCharacter);
            },
            typed));
    }

    /// <summary>
    /// Makes the edit of an accepted entry once it is known.
    /// </summary>
    /// <param name="resolve">Finds the edit.</param>
    /// <param name="punctuation">The text that accepted the entry.</param>
    public Task CommitAsync(Func<CancellationToken, Task<(long Version, TextEdit Edit)>> resolve, string? punctuation = null) =>
        CommitAsync(
            async token =>
            {
                var (version, edit) = await resolve(token);

                return new CommittedEdits(version, [edit], HasTypedCharacter: false);
            },
            punctuation);

    // Keep text and editing commands in order while Roslyn computes the actual change.
    // In particular, AvalonEdit's synchronous completion callback must not let the
    // triggering '(' reach the document before the asynchronous replacement returns.
    private async Task CommitAsync(Func<CancellationToken, Task<CommittedEdits>> resolve, string? punctuation)
    {
        if (owner.ViewModel is not { } vm || owner.IsReadOnly) return;
        CancelPending();
        var pending = _input.Begin((vm, owner.Document), punctuation);
        try
        {
            var result = await resolve(pending.Cancellation.Token);
            if (!_input.IsCurrent(pending) || pending.Cancellation.IsCancellationRequested) return;
            if (owner.ViewModel != vm || owner.Document != pending.Target.Document || result.Version is { } expected && vm.State.Version != expected)
            { vm.LanguageStatus = "The document changed before completion finished. Typed input was kept."; return; }
            if (result.Edits.Any(edit => edit.Start < 0 || edit.Length < 0 || edit.Start + edit.Length > owner.Document.TextLength))
            {
                throw new InvalidOperationException("The completion edit is outside the current document.");
            }

            Apply(result.Edits);
            if (result.HasTypedCharacter && punctuation is { Length: > 0 })
            {
                pending.Input.RemoveAt(0);
            }

            vm.LanguageStatus = "";
        }
        catch (OperationCanceledException) { vm.LanguageStatus = "Completion cancelled. Typed input was kept."; }
        catch (Exception exception) { vm.LanguageStatus = exception.Message; }
        finally
        {
            bool replayed = _input.IsCurrent(pending);
            if (replayed) Replay(pending);
            pending.Cancellation.Dispose();
            // A name accepted by typing its opening bracket starts a call, as typing the bracket after the name would have.
            if (replayed && punctuation is "(" && ReferenceEquals(owner.ViewModel, vm)) signature.Trigger();
        }
    }

    // The places are those before any of the edits, and the caret follows the first one.
    private void Apply(IReadOnlyList<TextEdit> edits)
    {
        if (edits.Count == 0)
        {
            return;
        }

        using (owner.Document.RunUpdate())
        {
            foreach (var edit in edits.OrderByDescending(edit => edit.Start))
            {
                owner.Document.Replace(edit.Start, edit.Length, edit.NewText);
            }
        }

        var shift = edits
            .Where(edit => edit.Start < edits[0].Start)
            .Sum(edit => edit.NewText.Length - edit.Length);
        owner.CaretOffset = edits[0].Start + shift + edits[0].NewText.Length;
    }

    public void CancelPending()
    {
        if (_input.Current is not { } pending) return;
        pending.Cancellation.Cancel(); Replay(pending);
    }

    private void Replay(CompletionInputQueue<(EditorViewModel ViewModel, TextDocument Document)>.Pending pending) => owner.RunSynced(() => _input.Replay(() =>
    {
        // Detach invokes this before exchanging buffers. Always update the
        // captured model, even when the dependency property already points to a new tab.
        if (owner.Document != pending.Target.Document) return;
        foreach (var input in pending.Input)
        {
            if (input.Text is not null) owner.TextArea.PerformTextInput(input.Text);
            else if (input.Command?.CanExecute(input.Parameter, owner.TextArea) == true) input.Command.Execute(input.Parameter, owner.TextArea);
        }
        pending.Target.ViewModel.State.Content = pending.Target.Document.Text;
        pending.Target.ViewModel.ReportCaret(owner.TextArea.Caret.Line, owner.TextArea.Caret.Column, owner.CaretOffset);
    }));

    private sealed class StudioCompletion(EditorCompletion owner, CompletionEntry entry, long version, long contextRevision)
        : CompletionRow(owner.Surface, entry.DisplayText, entry.Origin, entry.Tags)
    {
        private CompletionDetailsCard? _details;
        public bool IsRecommended => entry.Recommended;
        public override Visibility StarVisibility => entry.Recommended ? Visibility.Visible : Visibility.Collapsed;
        public override object Content => entry.Recommended ? "\u2605 " + entry.DisplayText : entry.DisplayText;
        public override object Details
        {
            get
            {
                _details ??= new CompletionDetailsCard(new HoverCard(owner.Surface), entry, version);
                if (!_details.IsDescribed) owner.Observe(owner.DescribeAsync(_details, entry, version));
                return _details;
            }
        }
        public override double Priority => entry.Recommended ? 1 : 0;
        public override void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) => owner.Observe(owner.AcceptCompletionAsync(entry, version, contextRevision, completionSegment, insertionRequestEventArgs));
    }
    private sealed class SnippetCompletion(EditorSurface owner, CodeSnippet snippet) : CompletionRow(owner, snippet.Shortcut, "Snippet", [], "snippet")
    {
        public override object Details => (snippet.OriginLabel.Length > 0 ? "Snippet (" + snippet.OriginLabel + "): " : "Snippet: ") + snippet.Title + " (Tab)";
        public override void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            if (insertionRequestEventArgs is TextCompositionEventArgs typed) typed.Handled = true;
            owner.InsertSnippet(snippet, completionSegment.Offset, completionSegment.Length);
        }
    }
    /// <param name="before">How far before the name being typed the expression starts. Both move when something is put in above them.</param>
    private sealed class PostfixCompletion(EditorSurface owner, PostfixTemplate template, int before) : CompletionRow(owner, template.Name, template.Example, [], "snippet")
    {
        public override object Details => "Becomes " + template.Example + " (Tab)";
        // A member with the same name is what was meant more often.
        public override double Priority => -1;
        public override void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            // Only Tab, Enter or a click rewrites the expression. A character that ends a name, as in "x.not(", is just typed.
            if (insertionRequestEventArgs is TextCompositionEventArgs) return;
            var start = completionSegment.Offset - before;
            owner.InsertSnippet(new CodeSnippet(template.Name, template.Example, ".cs", template.Body), start, completionSegment.EndOffset - start);
        }
    }
}
