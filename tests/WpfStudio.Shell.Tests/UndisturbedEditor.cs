using WpfStudio.App.ViewModels;

namespace WpfStudio.Shell.Tests;

internal static class UndisturbedEditor
{
    /// <summary>
    /// What an editor answers when no change of its project's files or resources overtakes the question, which is asked again
    /// until none does. An editor drops an answer for a state that has passed, on purpose, and word of the files a test has just
    /// written can arrive late and in several parts: the answer is then empty although nothing is wrong. It is empty too while the
    /// changed files are being read, which no revision tells.
    /// </summary>
    public static async Task<T> AskAsync<T>(this EditorViewModel editor, Func<CancellationToken, Task<T>> ask)
    {
        // Only against a hang: every round is quick, and a busy machine may need several.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        while (true)
        {
            long revision = editor.XamlContextRevision;
            var answer = await ask(timeout.Token);
            if (editor.XamlContextRevision == revision && editor.IsXamlContextAvailable) return answer;
            await Task.Delay(30, timeout.Token);
        }
    }
}
