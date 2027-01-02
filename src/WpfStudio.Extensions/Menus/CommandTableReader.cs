using System.Text;

namespace WpfStudio.Extensions.Menus;

/// <summary>
/// Reads the compiled menu table of a package. Its layout is described in <c>docs/vsix-support-plan.md</c>.
/// </summary>
public sealed class CommandTableReader
{
    private const int FirstSection = 20;

    // The number of names in a menu's or command's block of text.
    private const int TextCount = 6;

    private readonly TableCursor _table;
    private readonly List<CommandMenu> _menus = [];
    private readonly List<CommandGroup> _groups = [];
    private readonly List<CommandButton> _buttons = [];
    private readonly List<CommandCombo> _combos = [];
    private readonly List<CommandPlacement> _placements = [];
    private readonly List<CommandVisibility> _visibilities = [];
    private readonly List<CommandKeyBinding> _keys = [];
    private readonly List<CommandIconStrip> _icons = [];
    private readonly List<CommandKey> _used = [];
    private readonly Dictionary<Guid, string> _setNames = [];
    private readonly Dictionary<CommandKey, string> _keyNames = [];
    private Guid[] _sets = [];

    private CommandTableReader(byte[] plain) => _table = new TableCursor(plain);

    /// <summary>
    /// Reads a table.
    /// </summary>
    /// <exception cref="InvalidCommandTableException">The data isn't a menu table that can be read.</exception>
    public static CommandTable Read(ReadOnlySpan<byte> data) => new CommandTableReader(PackedTable.Unpack(data)).ReadAll();

    private CommandTable ReadAll()
    {
        _table.Take(FirstSection);
        ReadSymbols();
        while (_table.HasLeft(8) && ReadSection())
        {
        }

        return new CommandTable
        {
            Menus = _menus,
            Groups = _groups,
            Buttons = _buttons,
            Combos = _combos,
            Placements = _placements,
            Visibilities = _visibilities,
            KeyBindings = _keys,
            Icons = _icons,
            UsedCommands = _used,
            SetNames = _setNames,
            KeyNames = _keyNames
        };
    }

    private void ReadSymbols()
    {
        if (!_table.Take(4).SequenceEqual("Symb"u8))
        {
            throw new InvalidCommandTableException("The menu table doesn't start with its names.");
        }

        var count = _table.ReadCount();
        for (var index = 0; index < count; index++)
        {
            var set = _table.ReadGuid();
            _setNames[set] = _table.ReadText();
            var ids = _table.ReadCount();
            for (var number = 0; number < ids; number++)
            {
                var id = _table.ReadInt();
                _keyNames[new CommandKey(set, id)] = _table.ReadText();
            }
        }

        _sets = new Guid[_table.ReadCount()];
        for (var index = 0; index < _sets.Length; index++)
        {
            _sets[index] = _table.ReadGuid();
        }
    }

    // False once the rest holds only names again, or a section nobody has seen yet.
    private bool ReadSection()
    {
        var tag = Encoding.Latin1.GetString(_table.Take(4));
        Action? read = tag switch
        {
            "Menu"      => ReadMenu,
            "Grup"      => ReadGroup,
            "Cmmd"      => ReadButton,
            "Comb"      => ReadCombo,
            "Bimp"      => ReadIcons,
            "Plac"      => ReadPlacement,
            "Visi"      => ReadVisibility,
            "Keys"      => ReadKeyBinding,
            "\u00cfJ,2" => ReadUsedCommand,
            _           => null
        };
        if (read is null)
        {
            return false;
        }

        var count = _table.ReadCount();
        for (var index = 0; index < count; index++)
        {
            read();
        }

        return true;
    }

    private void ReadMenu()
    {
        var place = ReadPlace();
        var kind = (CommandMenuKind)((_table.ReadInt() >> 8) & 0xF);
        var flags = (CommandFlags)(uint)_table.ReadInt();
        _table.ReadShort();
        _menus.Add(new CommandMenu(place.Key, place.Parent, place.Priority, kind, flags, ReadTexts(_table.ReadShort())));
    }

    private void ReadGroup()
    {
        var place = ReadPlace();
        _table.ReadInt();
        _groups.Add(new CommandGroup(place.Key, place.Parent, place.Priority));
    }

    private void ReadButton()
    {
        var place = ReadPlace();
        var iconId = _table.ReadInt();
        var kind = (CommandButtonKind)_table.ReadInt();
        var flags = (CommandFlags)(uint)_table.ReadInt();
        var iconSet = SetAt(_table.ReadShort());
        _table.ReadShort();
        var texts = ReadTexts(_table.ReadInt());
        var hasIcon = iconSet != CommandSets.NoIcon;
        _buttons.Add(new CommandButton(place.Key, place.Parent, place.Priority, kind, flags, hasIcon ? new CommandKey(iconSet, iconId) : null, texts));
    }

    private void ReadCombo()
    {
        var place = ReadPlace();
        var list = _table.ReadInt();
        var width = _table.ReadInt();
        var kind = (CommandComboKind)_table.ReadInt();
        var flags = (CommandFlags)(uint)_table.ReadInt();
        _table.ReadShort();
        _combos.Add(new CommandCombo(place.Key, place.Parent, place.Priority, kind, flags, list, width, ReadTexts(_table.ReadShort())));
    }

    private void ReadIcons()
    {
        var set = SetAt(_table.ReadShort());
        _table.Take(6);
        var ids = new int[_table.ReadCount()];
        for (var index = 0; index < ids.Length; index++)
        {
            ids[index] = _table.ReadInt();
        }

        // Two unknown numbers, then the picture's width and height, which its own header repeats.
        _table.Take(16);
        var cellWidth = _table.ReadInt();
        var cellHeight = _table.ReadInt();
        _table.ReadInt();
        var length = DibSize.OfAll(_table.Rest()) ?? throw new InvalidCommandTableException("The menu table holds a picture that can't be read.");
        _icons.Add(new CommandIconStrip(set, ids, cellWidth, cellHeight, _table.Take(length).ToArray()));
    }

    private void ReadPlacement()
    {
        var place = ReadPlace();
        if (place.Parent is { } parent)
        {
            _placements.Add(new CommandPlacement(place.Key, parent, place.Priority));
        }
    }

    private void ReadVisibility()
    {
        var set = SetAt(_table.ReadShort());
        var context = SetAt(_table.ReadShort());
        _visibilities.Add(new CommandVisibility(new CommandKey(set, _table.ReadInt()), context));
    }

    private void ReadKeyBinding()
    {
        var set = SetAt(_table.ReadShort());
        var editor = SetAt(_table.ReadShort());
        var id = _table.ReadInt();
        _table.ReadInt();
        var first = ReadKeyStroke();
        var second = ReadKeyStroke();
        _keys.Add(new CommandKeyBinding(new CommandKey(set, id), editor, first, second.VirtualKey == 0 ? null : second));
    }

    private void ReadUsedCommand()
    {
        var set = SetAt(_table.ReadShort());
        _table.ReadShort();
        _used.Add(new CommandKey(set, _table.ReadInt()));
    }

    private KeyStroke ReadKeyStroke()
    {
        var key = _table.ReadByte();

        return new KeyStroke(key, (KeyStrokeModifiers)_table.ReadByte());
    }

    private Place ReadPlace()
    {
        var set = SetAt(_table.ReadShort());
        var parentSet = SetAt(_table.ReadShort());
        var id = _table.ReadInt();
        var parentId = _table.ReadInt();
        _table.ReadShort();
        var priority = _table.ReadShort();
        CommandKey? parent = parentSet == CommandSets.NoGroup ? null : new CommandKey(parentSet, parentId);

        return new Place(new CommandKey(set, id), parent, priority);
    }

    private CommandTexts ReadTexts(int length)
    {
        var texts = Encoding.Unicode
            .GetString(_table.Take(length))
            .Split('\0')
            .Concat(Enumerable.Repeat("", TextCount))
            .Take(TextCount)
            .ToArray();

        return new CommandTexts(texts[0], texts[1], texts[2], texts[3], texts[4], texts[5]);
    }

    // The table counts GUIDs from 1.
    private Guid SetAt(int number) => number > 0 && number <= _sets.Length
        ? _sets[number - 1]
        : throw new InvalidCommandTableException($"The menu table names GUID {number} of {_sets.Length}.");

    private sealed record Place(CommandKey Key, CommandKey? Parent, int Priority);
}
