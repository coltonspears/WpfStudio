namespace WpfStudio.Core.Text;

/// <summary>What a documentation comment above a declaration has to describe, besides the declaration itself.</summary>
/// <param name="TypeParameters">The names between angle brackets, without variance.</param>
/// <param name="Parameters">The names of what it takes, without the @ of an escaped one.</param>
/// <param name="Returns">It is a method, a delegate, an operator or an indexer that gives something back.</param>
public sealed record DeclarationSignature(IReadOnlyList<string> TypeParameters, IReadOnlyList<string> Parameters, bool Returns);

public static partial class CSharpDeclarations
{
    private static readonly DeclarationSignature Bare = new([], [], false);

    /// <summary>
    /// The declaration whose first token comes next after <paramref name="offset"/>. Null when something else follows, such
    /// as a statement in a method's body, a closing brace, a using directive or a namespace.
    /// </summary>
    public static DeclarationSignature? SignatureAfter(string text, int offset)
    {
        var next = new Scanner(text, offset);
        if (!next.Read()) return null;
        int target = next.Start;
        var scanner = new Scanner(text);
        var bodies = new Stack<bool>();
        while (scanner.Read() && scanner.Start <= target)
        {
            if (scanner.Is('}'))
            {
                bodies.TryPop(out _);
                continue;
            }
            if (scanner.Is(';')) continue;
            bool inType = bodies.TryPeek(out var isType) && isType;
            if (scanner.Start == target) return ReadSignature(scanner, inType);
            var declaration = scanner;
            switch (ReadHeader(ref scanner, inType))
            {
                case Header.CountedType or Header.ExtensionBlock:
                    bodies.Push(true);
                    break;
                case Header.Namespace:
                    bodies.Push(false);
                    break;
                case Header.Counted when scanner.Start > target:
                    return IsEnum(declaration) && (next.Is('[') || !next.Word.IsEmpty) ? Bare : null;
            }
        }
        return null;
    }

    private static bool SkipModifiers(ref Scanner scanner)
    {
        bool observable = false;
        while (scanner.Is('['))
            if (!scanner.SkipAttributes(ref observable) || !scanner.Read()) return false;
        while (scanner.IsModifier)
            if (!scanner.Read()) return false;
        return true;
    }

    private static bool IsEnum(Scanner scanner) => SkipModifiers(ref scanner) && scanner.Word is "enum";

    private static DeclarationSignature? ReadSignature(Scanner scanner, bool inType)
    {
        if (!SkipModifiers(ref scanner)) return null;
        var word = scanner.Word;
        bool isDelegate = word is "delegate" && scanner.Next != '*';
        bool isType = word is "class" or "struct" or "interface" or "enum" || word is "record" && scanner.NextIsWord;
        if (!isType && !isDelegate && !inType || word is "namespace" or "using" or "extern") return null;
        if (word is "event") return Bare;
        // A type's name follows its keyword. Everything else starts with the type it gives back, or, as a constructor does, with its own name.
        if (isType || isDelegate) scanner.Read();
        if (word is "record" && scanner.Word is "class" or "struct") scanner.Read();
        bool returns = !isType && scanner.Word is not "void";
        int words = 0;
        IReadOnlyList<string> typeParameters = [];
        do
        {
            if (scanner.Is(';') || scanner.Is('{') || scanner.Is('}') || scanner.Is('=') || scanner.Is(',') || scanner.Is(':') || scanner.IsArrow) break;
            if (scanner.Is('<')) typeParameters = ReadNames(ref scanner, '<', '>');
            else if (scanner.Word is "operator")
            {
                while (scanner.Read() && !scanner.Is('(')) { }
                return new([], ReadNames(ref scanner, '(', ')'), true);
            }
            else if (scanner.Word is "this" && scanner.Next == '[')
            {
                scanner.Read();
                return new([], ReadNames(ref scanner, '[', ']'), true);
            }
            else if (scanner.Is('('))
            {
                // Parameters follow a name. Other parentheses are a tuple among the types.
                if (!scanner.FollowsName)
                {
                    scanner.SkipBrackets();
                    words++;
                    continue;
                }
                return new(typeParameters, ReadNames(ref scanner, '(', ')'), returns && words > 1);
            }
            else if (scanner.Is('[')) scanner.SkipBrackets();
            else if (!scanner.Word.IsEmpty)
            {
                // Type arguments of the type it gives back are not its own: those come after the last name.
                typeParameters = [];
                words++;
            }
        }
        while (scanner.Read());
        // A property, a field, or a type without parameters. Only a type can have type parameters of its own here.
        return isType ? new(typeParameters, [], false) : words > 0 ? Bare : null;
    }

    /// <summary>The last name of each entry between the brackets: what <c>in T</c>, <c>ref int count = 1</c> and <c>[Attribute] string? name</c> declare.</summary>
    private static List<string> ReadNames(ref Scanner scanner, char open, char close)
    {
        var names = new List<string>();
        string? last = null;
        bool complete = false;
        int angles = 0;
        while (scanner.Read())
        {
            if (scanner.Is(close) && angles == 0) break;
            if (scanner.Is('[') || scanner.Is('(')) scanner.SkipBrackets();
            else if (scanner.Is('<')) angles++;
            else if (scanner.Is('>')) angles--;
            else if (scanner.Is(';') || scanner.Is('{') || scanner.Is('}')) break; // Incomplete code.
            else if (angles > 0) continue;
            else if (scanner.Is(',')) Add();
            else if (scanner.Is('=')) complete = true;
            else if (!complete && scanner.Name is { Length: > 0 } name) last = name;
        }
        Add();
        return names;

        void Add()
        {
            if (last is not null) names.Add(last);
            last = null;
            complete = false;
        }
    }
}
