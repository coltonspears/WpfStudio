using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace WpfStudio.Core.Text.RegexWorkbench;

/// <summary>What to evaluate: the pattern, the options that apply, the sample, and optionally a replacement and a split.</summary>
public sealed record RegexWorkbenchRequest(string Pattern, RegexOptions Options, string Sample, TimeSpan Timeout, string? Replacement = null, bool Split = false);

/// <summary>One capture of a group.</summary>
public sealed record RegexWorkbenchCapture(int Index, int Length, string Value);

/// <summary>A group of a match: its number and name, whether it took part, and every capture it made, last one first in <see cref="Value"/>.</summary>
public sealed record RegexWorkbenchGroup(int Number, string Name, bool Success, int Index, int Length, string Value, IReadOnlyList<RegexWorkbenchCapture> Captures)
{
    /// <summary>"1", or "year (2)" for a named group.</summary>
    public string Label => Name == Number.ToString(CultureInfo.InvariantCulture) ? Name : $"{Name} ({Number})";
}

/// <summary>One match: where it is, and its groups after group 0.</summary>
public sealed record RegexWorkbenchMatch(int Number, int Index, int Length, string Value, IReadOnlyList<RegexWorkbenchGroup> Groups);

/// <summary>Why the pattern cannot be used: the engine's message, and where in the pattern when it says.</summary>
public sealed record RegexWorkbenchError(string Message, int Offset = -1);

/// <summary>
/// The outcome of one evaluation. <see cref="Error"/> is set when the pattern is invalid (nothing else is then);
/// <see cref="Problem"/> when the sample was refused or the engine timed out, with whatever was found before that.
/// </summary>
public sealed record RegexWorkbenchEvaluation(
    RegexWorkbenchError? Error, string? Problem, IReadOnlyList<RegexWorkbenchMatch> Matches, bool MoreMatches, TimeSpan Elapsed,
    string? ReplaceResult, IReadOnlyList<string>? SplitPieces, bool TimedOut)
{
    public static RegexWorkbenchEvaluation Invalid(RegexWorkbenchError error) => new(error, null, [], false, TimeSpan.Zero, null, null, false);
    public static RegexWorkbenchEvaluation Refused(string problem) => new(null, problem, [], false, TimeSpan.Zero, null, null, false);

    /// <summary>"37 matches in 2 ms", "1 match in 0 ms", "No matches", or the limit when more were found than are listed.</summary>
    public string Summary
    {
        get
        {
            if (Error is not null) return "";
            if (MoreMatches) return $"More than {RegexWorkbenchEvaluator.MaxListedMatches.ToString("N0", CultureInfo.InvariantCulture)} matches: the first {RegexWorkbenchEvaluator.MaxListedMatches.ToString("N0", CultureInfo.InvariantCulture)} are listed";
            var count = Matches.Count;
            var time = $"{Math.Round(Elapsed.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)} ms";
            return count switch { 0 => $"No matches ({time})", 1 => $"1 match in {time}", _ => $"{count.ToString("N0", CultureInfo.InvariantCulture)} matches in {time}" };
        }
    }
}

/// <summary>
/// Runs a pattern against a sample with the same <see cref="Regex"/> engine the program will use, off the caller's thread,
/// with a match timeout. A newer request cancels an older one through the token, which is checked between matches; a single
/// runaway match ends at the timeout. Nothing the user typed runs as code: the pattern only goes to <see cref="Regex"/>.
/// </summary>
public static class RegexWorkbenchEvaluator
{
    /// <summary>Matches beyond this are counted as "more" but not listed or highlighted.</summary>
    public const int MaxListedMatches = 1000;
    /// <summary>Sample text longer than this (1 MB of characters) is refused rather than searched.</summary>
    public const int MaxSampleLength = 1024 * 1024;
    /// <summary>Values in the list are cut here; selecting the match shows all of it in the sample.</summary>
    public const int MaxShownValue = 200;
    /// <summary>The split is listed up to this many pieces.</summary>
    public const int MaxSplitPieces = 1000;
    /// <summary>A replacement whose substituted text passes this (1 MB of characters) is stopped and not shown.</summary>
    public const int MaxReplaceLength = 1024 * 1024;
    private const int MaxCapturesPerGroup = 100;

    /// <summary>"2 s", "0.5 s".</summary>
    public static string Describe(TimeSpan timeout) => $"{timeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} s";

    /// <summary>The pattern's error, or null when the engine accepts it with these options.</summary>
    public static RegexWorkbenchError? Validate(string pattern, RegexOptions options)
    {
        try
        {
            _ = new Regex(pattern, options);
            return null;
        }
        catch (RegexParseException exception)
        {
            return new(exception.Message, exception.Offset);
        }
        catch (ArgumentException exception)
        {
            return new(exception.Message);
        }
        catch (NotSupportedException exception)
        {
            return new(exception.Message);
        }
    }

    public static Task<RegexWorkbenchEvaluation> EvaluateAsync(RegexWorkbenchRequest request, CancellationToken token) =>
        Task.Run(() => Evaluate(request, token), token);

    /// <summary>Evaluates on the calling thread; <see cref="EvaluateAsync"/> is what a view model calls.</summary>
    public static RegexWorkbenchEvaluation Evaluate(RegexWorkbenchRequest request, CancellationToken token)
    {
        Regex regex;
        try
        {
            regex = new Regex(request.Pattern, request.Options, request.Timeout);
        }
        catch (RegexParseException exception)
        {
            return RegexWorkbenchEvaluation.Invalid(new(exception.Message, exception.Offset));
        }
        catch (ArgumentException exception)
        {
            return RegexWorkbenchEvaluation.Invalid(new(exception.Message));
        }
        catch (NotSupportedException exception)
        {
            return RegexWorkbenchEvaluation.Invalid(new(exception.Message));
        }
        if (request.Sample.Length > MaxSampleLength)
            return RegexWorkbenchEvaluation.Refused($"The sample text is longer than 1 MB ({request.Sample.Length.ToString("N0", CultureInfo.InvariantCulture)} characters). Shorten it to test the pattern.");

        var matches = new List<RegexWorkbenchMatch>();
        var more = false;
        var clock = Stopwatch.StartNew();
        var names = regex.GetGroupNames();
        var numbers = regex.GetGroupNumbers();
        try
        {
            for (var match = regex.Match(request.Sample); match.Success; match = match.NextMatch())
            {
                token.ThrowIfCancellationRequested();
                if (matches.Count == MaxListedMatches)
                {
                    more = true;
                    break;
                }
                matches.Add(Describe(match, matches.Count + 1, names, numbers));
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return TimedOut(request, matches, more, clock.Elapsed);
        }
        var elapsed = clock.Elapsed;

        string? replaced = null;
        IReadOnlyList<string>? pieces = null;
        try
        {
            token.ThrowIfCancellationRequested();
            if (request.Replacement is { } replacement)
            {
                replaced = Replace(regex, request.Sample, replacement, token);
                if (replaced is null)
                    return new(null, $"The replacement result would be longer than {MaxReplaceLength.ToString("N0", CultureInfo.InvariantCulture)} characters, so it is not shown. A substitution such as $_ repeats the whole sample for every match.",
                        matches, more, elapsed, "", null, false);
            }
            token.ThrowIfCancellationRequested();
            if (request.Split) pieces = regex.Split(request.Sample).Take(MaxSplitPieces + 1).ToArray();
        }
        catch (RegexMatchTimeoutException)
        {
            return TimedOut(request, matches, more, elapsed);
        }
        catch (ArgumentException exception)
        {
            return new(null, exception.Message, matches, more, elapsed, null, null, false);
        }
        return new(null, null, matches, more, elapsed, replaced, pieces, false);
    }

    /// <summary>
    /// Regex.Replace, stopped once the substituted text passes <see cref="MaxReplaceLength"/> (null then) and when the token is
    /// cancelled. The text between matches is at most the sample, so the result is bounded by the sample plus the limit.
    /// </summary>
    public static string? Replace(Regex regex, string sample, string replacement, CancellationToken token)
    {
        // Regex.Replace reads the replacement before searching, so a bad $ reference is reported even without a match.
        _ = regex.Replace("", replacement);
        long substituted = 0;
        try
        {
            return regex.Replace(sample, match =>
            {
                token.ThrowIfCancellationRequested();
                var text = match.Result(replacement);
                substituted += text.Length;
                if (substituted > MaxReplaceLength) throw new ReplacementTooLongException();
                return text;
            });
        }
        catch (ReplacementTooLongException)
        {
            return null;
        }
    }

    private sealed class ReplacementTooLongException : Exception;

    private static RegexWorkbenchEvaluation TimedOut(RegexWorkbenchRequest request, List<RegexWorkbenchMatch> matches, bool more, TimeSpan elapsed) =>
        new(null, $"Timed out after {Describe(request.Timeout)}: catastrophic backtracking is likely. Make the repeated parts unable to match the same text in more than one way, or try NonBacktracking.",
            matches, more, elapsed, null, null, true);

    private static RegexWorkbenchMatch Describe(Match match, int number, string[] names, int[] numbers)
    {
        var groups = new List<RegexWorkbenchGroup>(numbers.Length);
        for (var i = 1; i < numbers.Length; i++)
        {
            var group = match.Groups[numbers[i]];
            var captures = group.Captures.Take(MaxCapturesPerGroup).Select(capture => new RegexWorkbenchCapture(capture.Index, capture.Length, Shorten(capture.Value))).ToArray();
            groups.Add(new(numbers[i], names[i], group.Success, group.Index, group.Length, Shorten(group.Value), captures));
        }
        return new(number, match.Index, match.Length, Shorten(match.Value), groups);
    }

    /// <summary>Cuts a long value and shows line breaks and tabs, so each value stays on one line of the list.</summary>
    public static string Shorten(string value)
    {
        var shown = value.Length > MaxShownValue ? value[..MaxShownValue] + "…" : value;
        return shown.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);
    }
}
