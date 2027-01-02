using System.Text;
using WpfStudio.Extensions.Registration;
using WpfStudio.Extensions.Themes;

namespace WpfStudio.Extensions.Tests.Themes;

/// <summary>
/// Themes as registration files hold them.
/// </summary>
public sealed class ExtensionThemeTests
{
    private static readonly Guid Dark = new("1ded0138-47ce-435e-84ef-9ec1f439b749");

    [Fact]
    public void ColorsAreReadWithWhatTheThemeLeavesOut()
    {
        var theme = ThemeOf(Packed(
            new PackedColor("ToolWindowBackground", [1, 0x10, 0x20, 0x30, 0xFF], [1, 0xF0, 0xF1, 0xF2, 0x80]),
            new PackedColor("Größe", [0], [2, 5, 0, 0, 0])));

        Assert.Equal("Night", theme.Name);
        Assert.Equal(Dark, theme.Base);
        Assert.Equal(
            [
                new ThemeColor("Environment", "ToolWindowBackground") { Background = 0xFF102030, Foreground = 0x80F0F1F2 },
                new ThemeColor("Environment", "Größe")
            ],
            theme.Colors);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(70)]
    public void CutOffColorsAreLeftOutAltogether(int missing)
    {
        var data = Packed(new PackedColor("ToolWindowBackground", [1, 0x10, 0x20, 0x30, 0xFF], [1, 0xF0, 0xF1, 0xF2, 0x80]));

        Assert.Empty(ThemeOf(data[..Math.Max(0, data.Length - missing)]).Colors);
    }

    [Fact]
    public void ANameThatClaimsToBeEndlessIsNoReasonToFail()
    {
        var data = Packed(new PackedColor("A", [0], [0]));
        BitConverter.GetBytes(int.MaxValue).CopyTo(data, 32);

        Assert.Empty(ThemeOf(data).Colors);
        BitConverter.GetBytes(-5).CopyTo(data, 32);
        Assert.Empty(ThemeOf(data).Colors);
    }

    private static ExtensionTheme ThemeOf(byte[] data)
    {
        var text = $$"""
            [$RootKey$\Themes\{a4d6a176-b948-4b29-8c66-53c97a1ed7d0}]
            @="Night"
            "Name"="Night"
            "FallbackId"="{{{Dark}}}"
            [$RootKey$\Themes\{a4d6a176-b948-4b29-8c66-53c97a1ed7d0}\Environment]
            "Data"=hex:{{string.Join(",", data.Select(part => part.ToString("x2")))}}
            """;
        var registration = RegistrationReader.Read(PkgdefReader.Read(Encoding.UTF8.GetBytes(text)), "");

        return ExtensionTheme.Of(Assert.Single(registration.Themes));
    }

    private static byte[] Packed(params IReadOnlyList<PackedColor> colors)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(0);
        writer.Write(11);
        writer.Write(1);
        writer.Write(Guid.NewGuid().ToByteArray());
        writer.Write(colors.Count);
        foreach (var color in colors)
        {
            var name = Encoding.UTF8.GetBytes(color.Name);
            writer.Write(name.Length);
            writer.Write(name);
            writer.Write(color.Background);
            writer.Write(color.Foreground);
        }

        writer.Seek(0, SeekOrigin.Begin);
        writer.Write((int)stream.Length);

        return stream.ToArray();
    }

    private sealed record PackedColor(string Name, byte[] Background, byte[] Foreground);
}
