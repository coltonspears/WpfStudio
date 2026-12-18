using WpfStudio.Api.Models;

namespace WpfStudio.Api.Grpc;

/// <summary>
/// A gRPC request's .proto files and import folders as a collection file keeps them: relative to the collection's
/// folder when they are inside it, so the folder can be moved or shared with them, and absolute otherwise.
/// </summary>
public static class GrpcProtoPaths
{
    /// <summary>Before writing: paths under <paramref name="folder"/> become relative to it.</summary>
    public static void Store(GrpcRequestSettings? settings, string folder)
    {
        if (settings is null) return;
        settings.ProtoFiles = settings.ProtoFiles.Select(path => Relative(path, folder)).ToList();
        settings.ImportFolders = settings.ImportFolders.Select(path => Relative(path, folder)).ToList();
    }

    /// <summary>After reading: relative paths are made full again against <paramref name="folder"/>.</summary>
    public static void Load(GrpcRequestSettings? settings, string folder)
    {
        if (settings is null) return;
        settings.ProtoFiles = settings.ProtoFiles.Select(path => Full(path, folder)).ToList();
        settings.ImportFolders = settings.ImportFolders.Select(path => Full(path, folder)).ToList();
    }

    public static string Relative(string path, string folder)
    {
        if (path.Trim().Length == 0 || !Path.IsPathFullyQualified(path)) return path;
        var relative = Path.GetRelativePath(folder, path);
        return relative == "." || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative;
    }

    public static string Full(string path, string folder) =>
        path.Trim().Length == 0 || Path.IsPathFullyQualified(path) ? path : Path.GetFullPath(Path.Combine(folder, path));
}
