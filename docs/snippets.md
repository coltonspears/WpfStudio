# Snippets of your own and Surround with

WpfStudio has a built-in snippet catalog (`prop`, `obsprop`, `relay`, `dp`, `grid` and the others the README lists). You can add your own, in Visual Studio's `.snippet` format or in a small JSON form, and keep them in the repository for the whole team or in your own folder.

**Status: written on 2026-12-17 in a Linux container.** The file formats, the folders, the override order and the indentation of Surround with are tested on Linux; the editor and the shell parts are tested on Windows by CI. See [VALIDATION.md](../VALIDATION.md#your-own-snippets-and-surround-with-2026-12-17).

## Where the files go

| Folder | Who sees the snippets |
| --- | --- |
| `.wpfstudio/snippets` next to the open solution or project | Everyone who opens the repository. Commit the folder. |
| `snippets` in WpfStudio's data folder, `%LOCALAPPDATA%\WpfStudio\snippets` unless `WPFSTUDIO_DATA_DIRECTORY` says otherwise | You alone. **Open your snippets folder** in the command palette makes and shows it. |

Files ending in `.snippet` are read as Visual Studio snippets and files ending in `.json` as JSON snippets; other files are ignored. Subfolders are read too, four levels deep, and at most 500 files a folder, so a copy of Visual Studio's `My Code Snippets` folder works as it is.

Which snippet wins a shortcut:

1. A repository snippet.
2. A personal snippet.
3. A built-in one.

Two snippets with the same shortcut and language in the same folder: the first file by name wins and the other is skipped with a line in Output.

Snippets are read in the background once a document is open, again when a file in either folder changes (or the folder is created), when another solution is opened, and with **Reload snippets** in the command palette. A file or a snippet that cannot be used is skipped with one line in **Output** that names the file and says why; the same line is not repeated on every read.

Your snippets appear wherever the built-in ones do: in C# completion and by **Tab** after the shortcut, and in **Edit > Insert snippet…**, where they are marked *repository* or *personal* with their file. Snippets of type SurroundsWith appear in **Surround with…**.

## Visual Studio `.snippet` files

The supported part of the [Visual Studio snippet schema](https://learn.microsoft.com/visualstudio/ide/code-snippets-schema-reference):

```xml
<CodeSnippets xmlns="http://schemas.microsoft.com/VisualStudio/2005/CodeSnippet">
  <CodeSnippet Format="1.0.0">
    <Header>
      <Title>Observable property with a default</Title>
      <Shortcut>obsdef</Shortcut>
      <Description>A partial property that starts with a value</Description>
      <SnippetTypes>
        <SnippetType>Expansion</SnippetType>
      </SnippetTypes>
    </Header>
    <Snippet>
      <Declarations>
        <Literal>
          <ID>type</ID>
          <ToolTip>The property type</ToolTip>
          <Default>string</Default>
        </Literal>
        <Literal>
          <ID>name</ID>
          <Default>Title</Default>
        </Literal>
      </Declarations>
      <Code Language="csharp"><![CDATA[[ObservableProperty]
public partial $type$ $name$ { get; set; } = default!;$end$]]></Code>
    </Snippet>
  </CodeSnippet>
</CodeSnippets>
```

| Part | What it does here |
| --- | --- |
| `CodeSnippets` holding one or more `CodeSnippet`, or a lone `CodeSnippet` | Each `CodeSnippet` is one snippet. |
| `Header/Title`, `Shortcut`, `Description` | Shown in completion and the palette. Without a shortcut a snippet is offered only from the palette and Surround with. |
| `Header/SnippetTypes`: `Expansion`, `SurroundsWith` | Expansion (also when no type is given) is offered by its shortcut and in Insert snippet; SurroundsWith in Surround with. A snippet can be both. `Refactoring` is not supported. |
| `Declarations/Literal` and `Object` with `ID` and `Default` | An editable field. The first use is a tab stop with the default selected; later uses follow what you type. `Editable="false"` writes the default as plain text. |
| `Function` `ClassName()` | Filled with the name of the enclosing class. |
| `Code Language="csharp"` | Offered in C# files. |
| `Code Language="xaml"` or `"xml"` | Offered in XAML files. |
| `Code Delimiter` | Another character in place of `$`. |
| `$end$` | Where the caret goes when you press Enter. |
| `$selected$` | The selected lines, for Surround with. |
| `$$` | A dollar sign. |

Not supported:

- `Function` other than `ClassName()` (for example `SimpleTypeName(...)` or `GenerateSwitchCases(...)`): the field keeps its default.
- `Imports` and `References`: no `using` or assembly reference is added.
- `ToolTip` is read but not shown.
- `Code Kind` and `Format` are ignored.
- Other languages (`VB`, `cpp`, `html`, `sql` and the rest) are skipped with a line in Output.
- A default value cannot hold `$`; it is dropped from the default.

The XML is read with DTDs prohibited and no external references followed. A file over 512 KB is skipped.

## JSON snippets

The same fields as the built-in catalog, in an array or under `"snippets"`. Comments and trailing commas are allowed.

```json
{
  "snippets": [
    {
      "shortcut": "vm",
      "title": "View model",
      "language": "csharp",
      "body": [
        "public sealed partial class $Name=Main$ViewModel : ObservableObject",
        "{",
        "    $end$",
        "}"
      ]
    },
    {
      "title": "Card",
      "language": "xaml",
      "body": "<Border Style=\"{StaticResource Card}\">\n    $selected$$end$\n</Border>",
      "surroundsWith": true,
      "expansion": false
    }
  ]
}
```

| Field | Meaning |
| --- | --- |
| `shortcut` | The word you type before Tab. |
| `title`, `description` | Shown in completion and the palette. |
| `language` | `csharp` or `xaml`. |
| `body` | A string, or an array of lines. `$name=default$` is a field, a later `$name$` repeats it, `$end$` places the caret, `$selected$` takes the selection, `$classname$` is the enclosing class and `$$` is a dollar sign. |
| `surroundsWith` | Also offer it in Surround with (the body needs `$selected$`). Default false. |
| `expansion` | Offer it by its shortcut and in Insert snippet. Default true. |

Indent bodies with four spaces or a tab a level; they take the editor's indentation where they are inserted.

## Surround with

**Alt+Shift+S**, **Edit > Surround with…** or the command palette.

In C#, the palette lists your SurroundsWith snippets first, then `if`, `if … else`, `try … catch`, `try … finally`, `using`, `lock`, `for`, `foreach`, `while`, `#region` and `#if`. The wrapper takes whole lines: those the selection touches, or the caret's line when nothing is selected. It sits at the indentation of the least indented of them, the lines go one level in (in the editor's indentation, tabs or spaces) and keep their indentation relative to one another, and the file's line breaks are kept. The change is one undo step. The first field is selected: type over it, Tab to the next, Enter to finish.

In XAML, with whole elements selected (or the caret on an element's tag), the palette offers Border, Grid, StackPanel, ScrollViewer and Viewbox, and for several neighbours the panels among them. This is the same Wrap refactoring as **Ctrl+.**: a Grid.Row, DockPanel.Dock or such, and for one element its Margin and alignment, move to the new element. It applies at once in the editor, as one undo step. Your XAML SurroundsWith snippets are listed after them and wrap lines as in C#.

Why Alt+Shift+S and not Ctrl+Alt+S: on keyboards where AltGr types letters (Polish AltGr+S is ś), a Ctrl+Alt shortcut would take that letter away.
