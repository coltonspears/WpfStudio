using System.Globalization;
using System.Runtime.InteropServices;

namespace WpfStudio.Runtime.Design;

/// <summary>A voice that is installed in Windows.</summary>
public sealed record NarratorVoice(string Name, string Language);

/// <summary>Reads text aloud into a sound file.</summary>
public interface INarrator
{
    /// <summary>The voices installed; empty when Windows has none.</summary>
    IReadOnlyList<NarratorVoice> Voices { get; }
    /// <summary>Writes <paramref name="text"/> to a WAV file, in the voice named, or in the one Windows is set to.</summary>
    void Speak(string text, string? voice, string path);
}

/// <summary>The voices that come with Windows. Nothing leaves the machine.</summary>
public sealed class SpeechNarrator : INarrator
{
    private const string ModernVoices = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices";
    private const int Format48KHz16BitMono = 38, CreateForWrite = 3, IsNotXml = 16;

    public IReadOnlyList<NarratorVoice> Voices
    {
        get
        {
            var voices = new List<NarratorVoice>();
            object? speaker = null;
            try
            {
                speaker = Create("SAPI.SpVoice");
                foreach (var (name, language, _) in Installed(speaker)) voices.Add(new(name, language));
            }
            // A Windows without speech has no voices to offer; the video is then made with captions alone.
            catch (Exception exception) when (exception is COMException or NotSupportedException or InvalidCastException) { }
            finally { Release(speaker); }
            return voices;
        }
    }

    public void Speak(string text, string? voice, string path)
    {
        object? speaker = null, stream = null;
        try
        {
            speaker = Create("SAPI.SpVoice");
            stream = Create("SAPI.SpFileStream");
            dynamic output = stream, reader = speaker;
            output.Format.Type = Format48KHz16BitMono;
            output.Open(path, CreateForWrite, false);
            try
            {
                if (voice is { Length: > 0 })
                {
                    var installed = Installed(speaker);
                    int found = installed.FindIndex(candidate => candidate.Name.Equals(voice, StringComparison.OrdinalIgnoreCase));
                    if (found < 0) found = installed.FindIndex(candidate => candidate.Name.Contains(voice, StringComparison.OrdinalIgnoreCase));
                    if (found < 0) throw new InvalidOperationException($"Windows has no voice named '{voice}'. {(installed.Count == 0 ? "None is installed." : "Installed are: " + string.Join(", ", installed.Select(candidate => candidate.Name)) + ".")}");
                    reader.Voice = (dynamic)installed[found].Token;
                }
                reader.AudioOutputStream = output;
                reader.Speak(text, IsNotXml);
            }
            finally { output.Close(); }
        }
        catch (COMException exception) { throw new InvalidOperationException($"Windows could not read the narration aloud: {exception.Message}", exception); }
        finally
        {
            Release(stream);
            Release(speaker);
        }
    }

    private static object Create(string name) => Type.GetTypeFromProgID(name) is { } type && Activator.CreateInstance(type) is { } created ? created
        : throw new NotSupportedException("Windows speech is not installed.");

    private static void Release(object? instance)
    {
        if (instance is not null && Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance);
    }

    /// <summary>The classic voices, then the ones Windows 10 brought, which other programs see only when they ask for them.</summary>
    private static List<(string Name, string Language, object Token)> Installed(object speaker)
    {
        var voices = new List<(string Name, string Language, object Token)>();
        Add(((dynamic)speaker).GetVoices("", ""));
        try
        {
            dynamic category = Create("SAPI.SpObjectTokenCategory");
            category.SetId(ModernVoices, false);
            Add(category.EnumerateTokens("", ""));
        }
        catch (COMException) { }
        return voices;

        void Add(dynamic tokens)
        {
            for (int index = 0; index < (int)tokens.Count; index++)
            {
                dynamic token = tokens.Item(index);
                string name = token.GetDescription(0);
                // The description ends with the language, which is shown apart: "Microsoft Zira Desktop - English (United States)".
                int dash = name.IndexOf(" - ", StringComparison.Ordinal);
                if (dash > 0) name = name[..dash];
                if (voices.Any(voice => voice.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
                voices.Add((name, Language((string)token.GetAttribute("Language")), (object)token));
            }
        }
    }

    /// <summary>"409" or "409;9" as "en-US".</summary>
    private static string Language(string codes)
    {
        string first = codes.Split(';')[0];
        try { return int.TryParse(first, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int id) ? CultureInfo.GetCultureInfo(id).Name : ""; }
        catch (CultureNotFoundException) { return ""; }
    }
}
