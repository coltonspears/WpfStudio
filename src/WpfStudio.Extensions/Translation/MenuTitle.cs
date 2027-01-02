using System.Text;
using WpfStudio.Extensions.Menus;

namespace WpfStudio.Extensions.Translation;

/// <summary>
/// Reads the titles in a command table, where an ampersand marks the letter to press.
/// </summary>
public static class MenuTitle
{
    /// <summary>
    /// The title without the mark.
    /// </summary>
    public static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            // Two in a row stand for one that shows.
            if (text[index] == '&' && index + 1 < text.Length)
            {
                index++;
            }

            plain.Append(text[index]);
        }

        return plain.ToString();
    }

    /// <summary>
    /// The title a menu shows for a command.
    /// </summary>
    public static string Of(CommandTexts texts)
    {
        var text = texts.MenuText.Length > 0 ? texts.MenuText : texts.ButtonText;
        return Plain(text.Length > 0 ? text : texts.CommandName);
    }
}
