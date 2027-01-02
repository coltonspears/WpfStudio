using System.Text.RegularExpressions;
using WpfStudio.Extensions.Grammars.Patterns;
using WpfStudio.Extensions.Grammars.Rules;

namespace WpfStudio.Extensions.Grammars.Coloring;

/// <summary>
/// Reads one line.
/// </summary>
/// <param name="line">The line with its end.</param>
/// <param name="isFirst">Whether it is the file's first line.</param>
/// <param name="rules">The rules for each block.</param>
/// <param name="spans">Where the named parts go to.</param>
internal sealed class LineRun(string line, bool isFirst, RuleLists rules, SpanList spans)
{
    private readonly LineMatches _matches = new(line, isFirst);
    private readonly Stack<OpenBlock> _blocks = new();
    private int _at;
    private int _anchor = -1;

    /// <summary>
    /// Reads the whole line.
    /// </summary>
    /// <param name="before">What is open before it.</param>
    /// <returns>What is open after it.</returns>
    public LineState Run(LineState before)
    {
        Open(before);
        _anchor = before.HasTakenLineEnd ? 0 : -1;
        CloseFinished();

        return Read();
    }

    // Reads what a group has found by the rules of the group. The line ends with the group then, and its start is there already.
    private void Run(LineState before, int start)
    {
        _blocks.Push(new OpenBlock(before, start, -1));
        _at = start;
        Read();
    }

    private void Open(LineState state)
    {
        if (state.Outer is not null)
        {
            Open(state.Outer);
        }

        _blocks.Push(new OpenBlock(state, -1, -1));
    }

    private LineState Read()
    {
        while (_at < line.Length && Step())
        {
        }

        var open = _blocks.Peek().State;
        spans.AddTo(line.Length, open.Inner);

        return open;
    }

    // Some blocks go on only while each line begins in some way, such as quotes in Markdown.
    private void CloseFinished()
    {
        foreach (var block in _blocks.Reverse().ToArray())
        {
            if (block.State is not { Rule: BlockRule { IsWhile: true } rule, End: { } end })
            {
                continue;
            }

            if (_matches.Find(end, _at, _anchor == _at) is not { } match)
            {
                while (!ReferenceEquals(_blocks.Pop(), block))
                {
                }

                return;
            }

            spans.AddTo(match.Index, block.State.Inner);
            AddCaptures(match, rule.EndCaptures, block.State.Inner);
            _anchor = match.Index + match.Length;
            spans.AddTo(_anchor, block.State.Inner);
            _at = Math.Max(_at, _anchor);
        }
    }

    // Goes to the next place where a rule fits. False when none fits any more.
    private bool Step()
    {
        var block = _blocks.Peek();
        var isAnchored = _anchor == _at;
        var end = block.State is { End: { } pattern, Rule: BlockRule { IsWhile: false } } ? _matches.Find(pattern, _at, isAnchored) : null;
        var next = FindNext(block.State.Rule, isAnchored);
        if (end is null && next is null)
        {
            return false;
        }

        if (next is null || (end is not null && (end.Index < next.Match.Index || (end.Index == next.Match.Index && block.State.Rule is BlockRule { IsEndLast: false }))))
        {
            return end is not null && Close(block, end);
        }

        return next.Rule is BlockRule begun ? Begin(begun, next.Match) : Take((MatchRule)next.Rule, next.Match);
    }

    private FoundRule? FindNext(IPartRule block, bool isAnchored)
    {
        FoundRule? first = null;
        foreach (var rule in rules.For(block))
        {
            var pattern = rule is BlockRule begun ? begun.Begin : ((MatchRule)rule).Pattern;
            if (_matches.Find(pattern, _at, isAnchored) is not { } match || match.Index >= first?.Match.Index)
            {
                continue;
            }

            first = new FoundRule(rule, match);
            if (match.Index == _at)
            {
                break;
            }
        }

        return first;
    }

    private bool Close(OpenBlock block, Match match)
    {
        spans.AddTo(match.Index, block.State.Inner);
        var captures = block.State.Rule is BlockRule rule ? rule.EndCaptures : Captures.None;
        AddCaptures(match, captures, block.State.Names);
        var end = match.Index + match.Length;
        spans.AddTo(end, block.State.Names);
        _blocks.Pop();
        _anchor = block.Anchor;

        // A block that began and ended here without taking anything would do so forever.
        if (end == _at && block.Entered == _at)
        {
            _blocks.Push(block);

            return false;
        }

        _at = end;

        return true;
    }

    private bool Begin(BlockRule rule, Match match)
    {
        var outer = _blocks.Peek();
        spans.AddTo(match.Index, outer.State.Inner);
        var names = ScopePath.Add(outer.State.Inner, NameTemplate.Fill(rule.Name, match));
        AddCaptures(match, rule.BeginCaptures, names);
        var end = match.Index + match.Length;
        spans.AddTo(end, names);
        var last = NameTemplate.Refers(rule.End.Text) ? new Pattern(NameTemplate.FillEnd(rule.End.Text, match)) : rule.End;
        var state = new LineState(outer.State, rule, last, names, ScopePath.Add(names, NameTemplate.Fill(rule.ContentName, match)))
        {
            HasTakenLineEnd = end == line.Length
        };

        // The same block again at the same place would go on forever.
        if (end == _at && _blocks.Any(block => block.Entered == _at && ReferenceEquals(block.State.Rule, rule)))
        {
            return false;
        }

        _blocks.Push(new OpenBlock(state, _at, _anchor));
        _anchor = end;
        _at = end;

        return true;
    }

    private bool Take(MatchRule rule, Match match)
    {
        var block = _blocks.Peek();
        spans.AddTo(match.Index, block.State.Inner);
        var names = ScopePath.Add(block.State.Inner, NameTemplate.Fill(rule.Name, match));
        AddCaptures(match, rule.Captures, names);
        var end = match.Index + match.Length;
        spans.AddTo(end, names);
        if (end == _at)
        {
            return false;
        }

        _at = end;

        return true;
    }

    // Groups are within others, and each has the names of those around it as well.
    private void AddCaptures(Match match, Captures captures, ScopePath? names)
    {
        var open = new Stack<OpenGroup>();
        foreach (var number in captures.Numbers)
        {
            var group = match.Groups[number];
            if (!group.Success || group.Length == 0 || group.Index > match.Index + match.Length)
            {
                continue;
            }

            while (open.TryPeek(out var ended) && ended.End <= group.Index)
            {
                spans.AddTo(ended.End, ended.Names);
                open.Pop();
            }

            var outer = open.TryPeek(out var around) ? around.Names : names;
            spans.AddTo(group.Index, outer);
            var rule = captures.RuleOf(number);
            var own = ScopePath.Add(outer, NameTemplate.Fill(rule.Name, match));
            if (rule.Parts.Count > 0)
            {
                new LineRun(line[..(group.Index + group.Length)], isFirst && group.Index == 0, rules, spans).Run(new LineState(null, rule, null, own, own), group.Index);
            }
            else
            {
                open.Push(new OpenGroup(group.Index + group.Length, own));
            }
        }

        while (open.TryPop(out var last))
        {
            spans.AddTo(last.End, last.Names);
        }
    }

    private sealed record OpenBlock(LineState State, int Entered, int Anchor);

    private sealed record OpenGroup(int End, ScopePath? Names);

    private sealed record FoundRule(GrammarRule Rule, Match Match);
}
