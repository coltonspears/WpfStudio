using System.Text;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.Extensions.Templates;

/// <summary>
/// Writes the files of a template into a folder.
/// </summary>
/// <param name="folder">The folder.</param>
/// <param name="values">What stands for each parameter.</param>
public sealed class TemplateWriter(string folder, IReadOnlyDictionary<string, string> values)
{
    private readonly string _root = Path.GetFullPath(folder);

    /// <summary>
    /// Says where files go, without writing them.
    /// </summary>
    /// <param name="files">The files.</param>
    /// <param name="name">The name of files for which the template has none.</param>
    /// <returns>The places.</returns>
    /// <exception cref="InvalidVsixException">A file would leave the folder.</exception>
    /// <exception cref="IOException">There is such a file already.</exception>
    public IReadOnlyList<PlannedFile> Plan(IReadOnlyList<TemplateFile> files, string name)
    {
        var targets = files.Select(file => TargetOf(file, files.Count == 1 ? name : Path.GetFileName(file.Source))).ToList();

        return [.. files.Zip(targets, (file, target) => new PlannedFile(file, PlaceOf(target, targets)))];
    }

    /// <summary>
    /// Writes files. When one can't be written, none is left behind.
    /// </summary>
    /// <param name="source">The template's folder.</param>
    /// <param name="files">The files.</param>
    public async Task WriteAsync(string source, IReadOnlyList<PlannedFile> files)
    {
        List<string> written = [];
        try
        {
            foreach (var file in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file.Path) ?? _root);
                written.Add(file.Path);
                await WriteAsync(Inside(source, file.Template.Source), file);
            }
        }
        catch
        {
            written.ForEach(File.Delete);

            throw;
        }
    }

    private static string Inside(string folder, string path)
    {
        var root = Path.GetFullPath(folder);
        var full = Path.GetFullPath(Path.Combine(root, path));

        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? full
            : throw new InvalidVsixException($"The template names a file outside its folder: {path}");
    }

    private async Task WriteAsync(string source, PlannedFile file)
    {
        if (!file.Template.IsFilled)
        {
            File.Copy(source, file.Path, overwrite: false);

            return;
        }

        using var reader = new StreamReader(source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: true);
        var text = TemplateText.Fill(await reader.ReadToEndAsync(), ValuesFor(file.Path));
        await File.WriteAllTextAsync(file.Path, text, reader.CurrentEncoding);
    }

    private string TargetOf(TemplateFile file, string name) => TemplateText.Fill(file.Target.Length > 0 ? file.Target : name, values).Replace('/', '\\');

    // "Window1.xaml\Window1.xaml.cs" puts the second file below the first in the tree, not into a folder.
    private string PlaceOf(string target, IReadOnlyList<string> targets)
    {
        var parent = Path.GetDirectoryName(target) ?? "";
        var place = Inside(_root, targets.Contains(parent, StringComparer.OrdinalIgnoreCase) ? Path.Combine(Path.GetDirectoryName(parent) ?? "", Path.GetFileName(target)) : target);

        return File.Exists(place) || Directory.Exists(place) ? throw new IOException($"{Path.GetFileName(place)} already exists in this folder.") : place;
    }

    // These two are about the file that they stand in, and not about what the user typed.
    private Dictionary<string, string> ValuesFor(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);

        return new Dictionary<string, string>(values)
        {
            ["$itemname$"] = name,
            ["$safeitemname$"] = SafeName.Of(name)
        };
    }
}
