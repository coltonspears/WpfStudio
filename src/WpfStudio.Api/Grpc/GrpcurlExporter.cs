using System.Text;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;

namespace WpfStudio.Api.Grpc;

/// <summary>A gRPC request as a grpcurl command line, with variables filled in, for a terminal or a bug report.</summary>
public static class GrpcurlExporter
{
    /// <param name="includeSecrets">False leaves credentials and secret variables as placeholders, as Copy as does for HTTP requests.</param>
    public static string Export(ApiRequest request, ApiCollection? collection, ApiEnvironment? environment, CurlShell shell = CurlShell.Bash, bool includeSecrets = true)
    {
        var settings = request.Grpc ?? new GrpcRequestSettings();
        if (settings.Service.Length == 0 || settings.Method.Length == 0) throw new ApiRequestException("Choose the service and the method before copying the call.");
        var snapshot = RequestSnapshot.Create(request, collection, environment, includeSecrets);
        var variables = includeSecrets
            ? new VariableResolver(collection?.Variables, environment?.Variables)
            : new VariableResolver(collection?.Variables.Where(variable => !variable.Secret), environment?.Variables.Where(variable => !variable.Secret));
        Func<string, string> quote = shell == CurlShell.Cmd ? CurlExporter.QuoteForCmd : CurlExporter.Quote;
        var builder = new StringBuilder("grpcurl");
        StringBuilder Line() => builder.Append(shell == CurlShell.Cmd ? " ^\n  " : " \\\n  ");
        var address = snapshot.Address;
        if (address.Scheme == "http") Line().Append("-plaintext");
        else if (!snapshot.VerifyCertificates) Line().Append("-insecure");
        if (!settings.UseReflection)
        {
            var folders = new List<string>();
            foreach (var folder in settings.ImportFolders.Where(folder => folder.Trim().Length > 0)) Add(folders, folder.Trim());
            var files = new List<(string Folder, string Name)>();
            foreach (var file in settings.ProtoFiles.Where(file => file.Trim().Length > 0))
            {
                var full = file.Trim();
                var root = folders.FirstOrDefault(folder => !Path.GetRelativePath(folder, full).StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(Path.GetRelativePath(folder, full)))
                    ?? Path.GetDirectoryName(full) ?? ".";
                Add(folders, root);
                files.Add((root, Path.GetRelativePath(root, full).Replace('\\', '/')));
            }
            foreach (var folder in folders) Line().Append("-import-path ").Append(quote(folder));
            foreach (var (_, name) in files) Line().Append("-proto ").Append(quote(name));
        }
        foreach (var (key, value) in snapshot.AllHeaders(basicAsHeader: true, withContentType: false)) Line().Append("-H ").Append(quote(key + ": " + value));
        if (settings.DeadlineSeconds is > 0 and var seconds) Line().Append("-max-time ").Append(seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (request.Body.Trim().Length > 0) Line().Append("-d ").Append(quote(variables.Resolve(request.Body)));
        var port = address.IsDefaultPort ? (address.Scheme == "http" ? 80 : 443) : address.Port;
        Line().Append(address.Host).Append(':').Append(port);
        builder.Append(' ').Append(quote(settings.Service + "/" + settings.Method));
        return builder.ToString();

        static void Add(List<string> folders, string folder)
        {
            if (!folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) folders.Add(folder);
        }
    }
}
