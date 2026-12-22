using WpfStudio.Core.IO;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Packages;

/// <summary>A file a package operation wrote, with what it held before, so a failed restore can put it back.</summary>
public sealed record WrittenPackageFile(string Path, string Before, string After, bool Created);

/// <summary>
/// Reads and writes the files of a <see cref="PackageEditPlan"/> in their own encoding: the byte order mark, or its absence, and the code
/// page of an old file all survive, so the only bytes that change are the edited characters.
/// </summary>
public static class PackageEditFiles
{
    /// <summary>A file's text, or null when it does not exist or cannot be read. For <see cref="PackageEditPlanner"/>; call it off the UI thread.</summary>
    public static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? TextEncoding.Decode(File.ReadAllBytes(path)).Text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes every file of the plan, after checking that none changed since the plan read it and none is read-only; if one is, nothing
    /// is written and an <see cref="IOException"/> names it. Each file is replaced in one step. When a write still fails part-way, the
    /// files already written are put back and the <see cref="IOException"/> names the file that failed and any that could not be put back.
    /// </summary>
    public static async Task<IReadOnlyList<WrittenPackageFile>> WriteAsync(PackageEditPlan plan, CancellationToken cancellationToken)
    {
        var encodings = new List<(PlannedFileEdit File, System.Text.Encoding Encoding, bool Created)>();
        foreach (var file in plan.Files)
        {
            if (!File.Exists(file.Path))
            {
                if (file.Before.Length > 0) throw new IOException($"{file.Path} was deleted after the change was prepared. Nothing was written; check again.");
                encodings.Add((file, new System.Text.UTF8Encoding(false), true));
                continue;
            }
            if (File.GetAttributes(file.Path).HasFlag(FileAttributes.ReadOnly))
                throw new IOException($"{Path.GetFileName(file.Path)} is read-only (checked out by source control?). Nothing was written; make it writable, then try again.");
            var (text, encoding) = TextEncoding.Decode(await File.ReadAllBytesAsync(file.Path, cancellationToken).ConfigureAwait(false));
            if (text != file.Before) throw new IOException($"{Path.GetFileName(file.Path)} changed after the change was prepared. Nothing was written; check again.");
            encodings.Add((file, encoding, false));
        }
        var written = new List<WrittenPackageFile>();
        foreach (var (file, encoding, created) in encodings)
        {
            // Once the first file is written the rest must follow, or the ones written are put back: never a half-updated solution.
            try
            {
                await AtomicFile.WriteAsync(file.Path, TextEncoding.Encode(file.After, encoding).Bytes, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var kept = await PutBackAsync(written).ConfigureAwait(false);
                var putBack = written.Count == 0 ? "Nothing was written."
                    : kept.Count == 0 ? $"The {written.Count} file{(written.Count == 1 ? "" : "s")} already written {(written.Count == 1 ? "was" : "were")} put back."
                    : $"These files were changed and could not be put back: {string.Join(", ", kept)}.";
                throw new IOException($"{file.Path} could not be written: {ex.Message} {putBack}", ex);
            }
            written.Add(new(file.Path, file.Before, file.After, created));
        }
        return written;
    }

    /// <summary>Like <see cref="UndoAsync"/>, but a file that cannot be put back is named instead of stopping the others.</summary>
    private static async Task<IReadOnlyList<string>> PutBackAsync(IReadOnlyList<WrittenPackageFile> files)
    {
        var kept = new List<string>();
        foreach (var file in files)
        {
            try
            {
                kept.AddRange(await UndoAsync([file]).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                kept.Add(file.Path);
            }
        }
        return kept;
    }

    /// <summary>Puts back each file that still holds what was written, deleting the ones the operation created. Returns the files left as they are.</summary>
    public static async Task<IReadOnlyList<string>> UndoAsync(IReadOnlyList<WrittenPackageFile> files)
    {
        var kept = new List<string>();
        foreach (var file in files)
        {
            if (!File.Exists(file.Path))
            {
                kept.Add(file.Path);
                continue;
            }
            var (text, encoding) = TextEncoding.Decode(await File.ReadAllBytesAsync(file.Path).ConfigureAwait(false));
            if (text != file.After)
            {
                kept.Add(file.Path);
                continue;
            }
            if (file.Created) File.Delete(file.Path);
            else await AtomicFile.WriteAsync(file.Path, TextEncoding.Encode(file.Before, encoding).Bytes).ConfigureAwait(false);
        }
        return kept;
    }
}
