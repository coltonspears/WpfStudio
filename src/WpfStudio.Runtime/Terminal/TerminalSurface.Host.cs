using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using WpfStudio.Contracts;
using WpfStudio.Core.Agents;

namespace WpfStudio.Runtime.Terminal;

/// <summary>What the page asks of the program it is in: the clipboard, a menu, and where links go.</summary>
public sealed partial class TerminalSurface
{
    private sealed partial class Renderer
    {
        private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

        public ITerminalHost? Host
        {
            get;
            set
            {
                if (ReferenceEquals(field, value)) return;
                if (field is not null) field.LookChanged -= ShowLook;
                field = value;
                if (field is not null) field.LookChanged += ShowLook;
            }
        }

        // The page has its colours before it draws for the first time.
        private async Task FollowLookAsync(CoreWebView2 core)
        {
            if (Host is not { } host) return;
            Browser.DefaultBackgroundColor = BackgroundOf(host.Look);
            await core.AddScriptToExecuteOnDocumentCreatedAsync($"window.hostLook = {host.Look.ToJson()}; window.isPowerShell = {(session.IsPowerShell ? "true" : "false")};");
        }

        private void ShowLook()
        {
            if (Host is not { } host || Browser.CoreWebView2 is not { } core) return;
            Browser.DefaultBackgroundColor = BackgroundOf(host.Look);
            core.PostWebMessageAsJson($$"""{"type":"look","look":{{host.Look.ToJson()}}}""");
        }

        private static System.Drawing.Color BackgroundOf(TerminalLook look)
        {
            var colour = (Color)ColorConverter.ConvertFromString(look.Colours.Background);
            return System.Drawing.Color.FromArgb(colour.R, colour.G, colour.B);
        }

        private void Post<T>(T message) => Browser.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message, Web));

        private void OnHostMessage(JsonElement message)
        {
            if (Host is not { } host) return;
            switch (message.GetProperty("type").GetString())
            {
                case "copy":
                    host.Clipboard.TrySetText(message.GetProperty("data").GetString() ?? "");
                    break;
                case "paste":
                    Paste(host);
                    break;
                case "menu":
                    ShowMenu(host, message.GetProperty("selection").GetString() ?? "");
                    break;
                case "resolve":
                    ResolveAsync(host, message.GetProperty("id").GetInt32(), [.. message.GetProperty("paths").EnumerateArray().Take(32).Select(path => path.GetString() ?? "")]).Forget();
                    break;
                case "open":
                    OpenAsync(host, message.GetProperty("path").GetString() ?? "", Place(message, "line"), Place(message, "column")).Forget();
                    break;
                case "browse":
                    OpenPage(host, message.GetProperty("address").GetString());
                    break;
            }
        }

        // A program can write any number after a file's name, also one that is no line.
        private static int Place(JsonElement message, string name) => message.GetProperty(name).TryGetInt32(out int place) ? place : 1;

        // Without text on the clipboard the program gets the key itself: an agent takes a picture from the clipboard that way.
        private void Paste(ITerminalHost host) => Post(new
        {
            Type = "paste",
            Data = host.Clipboard.TryGetText() is { } text ? TerminalPaste.Clean(text) : null
        });

        private static void OpenPage(ITerminalHost host, string? address)
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out var page) && (page.Scheme == Uri.UriSchemeHttp || page.Scheme == Uri.UriSchemeHttps)) host.OpenPage(page.AbsoluteUri);
        }

        // The disk is asked off the UI thread: a drive can be asleep or on a slow line.
        private async Task ResolveAsync(ITerminalHost host, int id, string[] paths)
        {
            string[] folders = [session.WorkingDirectory, .. host.LinkFolders];
            var files = await Task.Run(() => paths.Select(path => TerminalLinks.Resolve(path, folders)).ToArray());
            if (Volatile.Read(ref disposed) == 0) Post(new { Type = "resolved", Id = id, Files = files });
        }

        private async Task OpenAsync(ITerminalHost host, string path, int line, int column)
        {
            string[] folders = [session.WorkingDirectory, .. host.LinkFolders];
            try
            {
                if (await Task.Run(() => TerminalLinks.Resolve(path, folders)) is { } found) host.OpenFile(found, Math.Max(1, line), Math.Max(1, column));
            }
            catch (Exception exception)
            {
                host.Report("The file could not be opened: " + exception.Message);
            }
        }

        private void ShowMenu(ITerminalHost host, string selection)
        {
            var menu = new ContextMenu
            {
                PlacementTarget = Browser,
                Placement = PlacementMode.MousePoint
            };
            Add("Copy", "Ctrl+C", selection.Length > 0, () =>
            {
                host.Clipboard.TrySetText(selection);
                Post(new { Type = "deselect" });
            });
            Add("Paste", "Ctrl+V", true, () => Paste(host));
            Add("Select all", "", true, () => Post(new { Type = "selectAll" }));
            menu.Items.Add(new Separator());
            Add("Find…", "Ctrl+Shift+F", true, () => Post(new { Type = "find" }));
            Add("Clear", "", true, () => Post(new { Type = "clear" }));
            menu.IsOpen = true;

            void Add(string header, string gesture, bool isEnabled, Action run)
            {
                var item = new MenuItem
                {
                    Header = header,
                    InputGestureText = gesture,
                    IsEnabled = isEnabled
                };
                item.Click += (_, _) => run();
                menu.Items.Add(item);
            }
        }
    }
}
