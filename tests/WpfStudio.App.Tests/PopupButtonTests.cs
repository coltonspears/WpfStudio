using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace WpfStudio.App.Tests;

/// <summary>
/// The click that closes a popup goes on to what is under it. When that is the button that opened the popup it opens again, so
/// such a button must not take the mouse while its popup is open.
/// </summary>
public sealed partial class PopupButtonTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void AButtonLeavesTheMouseAloneWhileItsPopupIsOpen()
    {
        var root = IconNameTests.FindRoot();
        var unguarded = new List<string>();
        int seen = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
            var elements = XDocument.Load(file).Descendants().ToArray();
            foreach (var popup in elements.Where(element => element.Name.LocalName == "Popup" && (string?)element.Attribute("StaysOpen") == "False"))
            {
                var target = ElementName().Match((string?)popup.Attribute("PlacementTarget") ?? "");
                if (!target.Success) continue;
                var button = elements.Single(element => (string?)element.Attribute(Xaml + "Name") == target.Groups["name"].Value);
                if (!button.Name.LocalName.EndsWith("Button", StringComparison.Ordinal)) continue;
                seen++;
                bool isGuarded = button.Attribute("IsHitTestVisible") is not null
                    || button.Elements().Any(element => element.Name.LocalName.EndsWith(".IsHitTestVisible", StringComparison.Ordinal));
                if (!isGuarded) unguarded.Add($"{Path.GetRelativePath(root, file)}: {target.Groups["name"].Value}");
            }
        }
        Assert.Empty(unguarded);
        Assert.True(seen >= 10, $"Only {seen} buttons with a popup were found.");
    }

    [GeneratedRegex("ElementName=(?<name>\\w+)")]
    private static partial Regex ElementName();
}
