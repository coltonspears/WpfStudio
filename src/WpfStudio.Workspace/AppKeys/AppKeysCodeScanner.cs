using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static WpfStudio.Workspace.AppKeys.AppKeysGestureText;

namespace WpfStudio.Workspace.AppKeys;

/// <summary>
/// Reads the keys a C# file defines, from its syntax alone: <c>new KeyBinding(…)</c>, <c>new MouseBinding(…)</c>,
/// <c>new KeyGesture(Key.X, ModifierKeys.Y)</c>, <c>RoutedUICommand</c> and <c>RoutedCommand</c> made with an
/// <c>InputGestureCollection</c>, <c>X.InputGestures.Add(…)</c>, <c>InputBindings.Add(…)</c>,
/// <c>CommandManager.RegisterClassInputBinding</c> and <c>CommandBinding</c>s. Only literal keys and modifiers
/// (<c>Key.S</c>, <c>ModifierKeys.Control | ModifierKeys.Shift</c>) are read; anything else is "set in code". A gesture a
/// constructor would refuse is reported, since that line throws when it runs.
/// </summary>
internal static class AppKeysCodeScanner
{
    private static readonly string[] Markers = ["KeyBinding", "KeyGesture", "MouseBinding", "MouseGesture", "InputGesture", "RoutedUICommand", "RoutedCommand",
        "InputBinding", "CommandBinding", "KeyDown"];

    private const string InCode = "set in code";

    /// <summary>Whether the text can hold anything this reads, so that most files are never parsed.</summary>
    internal static bool MayHold(string text) => Markers.Any(marker => text.Contains(marker, StringComparison.Ordinal));

    internal static AppKeysFileScan Scan(string path, string text, CancellationToken token)
    {
        var scan = new AppKeysFileScan(path);
        if (!MayHold(text)) return scan;
        var tree = CSharpSyntaxTree.ParseText(text, path: path, cancellationToken: token);
        new Reader(scan, tree, token).Run();
        return scan;
    }

    private sealed class Reader(AppKeysFileScan scan, SyntaxTree tree, CancellationToken token)
    {
        private readonly HashSet<SyntaxNode> _consumed = [];
        /// <summary>"AppCommands.Save" for every routed command this file defines, so a bare <c>Save</c> inside AppCommands is known.</summary>
        private readonly HashSet<string> _commands = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _owners = new(StringComparer.Ordinal);

        public void Run()
        {
            var root = tree.GetRoot(token);
            var nodes = root.DescendantNodes().ToList();
            foreach (var node in nodes)
                if (node is BaseObjectCreationExpressionSyntax creation && TypeName(creation) is "RoutedUICommand" or "RoutedCommand" && CommandName(creation) is { } name)
                    _commands.Add(name);
            for (var i = 0; i < nodes.Count; i++)
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                switch (nodes[i])
                {
                    case BaseObjectCreationExpressionSyntax creation when !_consumed.Contains(creation):
                        Creation(creation);
                        break;
                    case InvocationExpressionSyntax invocation:
                        Invocation(invocation);
                        break;
                    case MethodDeclarationSyntax method when method.Modifiers.Any(SyntaxKind.OverrideKeyword) && method.Identifier.ValueText is "OnKeyDown" or "OnPreviewKeyDown":
                        HandlesKeys(method);
                        break;
                    case AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.AddAssignmentExpression } assignment when LastName(assignment.Left) is "KeyDown" or "PreviewKeyDown":
                        HandlesKeys(assignment);
                        break;
                }
            }
        }

        private void HandlesKeys(SyntaxNode node)
        {
            if (ClassOf(node) is { } type) scan.ClassesHandlingKeys.Add(type);
        }

        private void Creation(BaseObjectCreationExpressionSyntax creation)
        {
            switch (TypeName(creation))
            {
                case "KeyBinding":
                    KeyBinding(creation);
                    break;
                case "MouseBinding":
                    MouseBinding(creation);
                    break;
                case "RoutedUICommand" or "RoutedCommand":
                    RoutedCommand(creation);
                    break;
                case "CommandBinding":
                    CommandBinding(creation);
                    break;
                case "KeyGesture" or "MouseGesture":
                    // A gesture made on its own, kept in a variable or handed to something this does not follow.
                    var (gesture, display) = Gesture(creation);
                    var (line, column) = Position(creation);
                    scan.CommandGestures.Add(new("", gesture, display, scan.Path, line, column, creation.SpanStart, HeadLength(creation)) { CodeClass = ClassOf(creation) });
                    break;
            }
        }

        private void Invocation(InvocationExpressionSyntax invocation)
        {
            if (invocation.Expression is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Add" } add || invocation.ArgumentList.Arguments.Count != 1) return;
            if (add.Expression is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "InputGestures" } gestures) return;
            // SaveCommand.InputGestures.Add(new KeyGesture(…)): the command gets the gesture wherever it is bound.
            var command = CommandOf(gestures.Expression, invocation);
            var argument = invocation.ArgumentList.Arguments[0].Expression;
            var (gesture, display) = Gesture(argument);
            var (line, column) = Position(argument);
            scan.CommandGestures.Add(new(command.Id, gesture, display, scan.Path, line, column, argument.SpanStart, HeadLength(argument)) { CodeClass = ClassOf(invocation) });
        }

        // ------------------------------------------------------------------ Bindings

        private void KeyBinding(BaseObjectCreationExpressionSyntax creation)
        {
            var arguments = Arguments(creation);
            AppKeysGesture? gesture = null;
            var display = InCode;
            (string Display, string Id) command = arguments.Count > 0 ? CommandOf(arguments[0], creation) : ("", "");
            bool viaProperties = false;
            if (arguments.Count == 2) (gesture, display) = Gesture(arguments[1]);
            else if (arguments.Count == 3)
            {
                if (KeyLiteral(arguments[1]) is { } key && ModifiersLiteral(arguments[2]) is { } modifiers)
                {
                    gesture = new(key, modifiers);
                    display = gesture.Display;
                    // KeyBinding(ICommand, Key, ModifierKeys) builds a KeyGesture, which checks the pair.
                    if (!IsValid(key, modifiers)) Refused(creation, gesture);
                }
            }
            int? initialKey = null;
            AppKeysModifiers? initialModifiers = null;
            bool unknown = false;
            foreach (var (name, value) in Initializer(creation))
                switch (name)
                {
                    case "Gesture":
                        (gesture, display) = Gesture(value);
                        viaProperties = false;
                        unknown = gesture is null;
                        break;
                    case "Key":
                        if (KeyLiteral(value) is { } key) initialKey = key; else unknown = true;
                        viaProperties = true;
                        break;
                    case "Modifiers":
                        if (ModifiersLiteral(value) is { } modifiers) initialModifiers = modifiers; else unknown = true;
                        viaProperties = true;
                        break;
                    case "Command":
                        command = CommandOf(value, creation);
                        break;
                }
            if (viaProperties)
            {
                if (unknown) (gesture, display) = (null, InCode);
                else
                {
                    gesture = new(initialKey ?? gesture?.Key ?? 0, initialModifiers ?? gesture?.Modifiers ?? AppKeysModifiers.None);
                    display = gesture.Display;
                    if (!IsValid(gesture.Key, gesture.Modifiers))
                        Report(AppKeysRules.TypingKey, "Warning", IsLetterOrDigit(gesture.Key)
                            ? $"{display} has no Ctrl, Alt or Windows, so it fires on plain typing, also while a text box has focus. Set through Key and Modifiers WPF lets it through; in the KeyBinding or KeyGesture constructor it throws NotSupportedException."
                            : $"{display} fires as soon as the modifier key itself is pressed.",
                            AppKeysXamlScanner.Fix(gesture.Key, gesture.Modifiers), creation, display);
                }
            }
            AddBinding(creation, AppKeysKind.KeyBinding, gesture, display, command);
        }

        private void MouseBinding(BaseObjectCreationExpressionSyntax creation)
        {
            var arguments = Arguments(creation);
            AppKeysGesture? gesture = null;
            var display = InCode;
            (string Display, string Id) command = arguments.Count > 0 ? CommandOf(arguments[0], creation) : ("", "");
            if (arguments.Count == 2) (gesture, display) = Gesture(arguments[1]);
            foreach (var (name, value) in Initializer(creation))
                switch (name)
                {
                    case "Gesture":
                        (gesture, display) = Gesture(value);
                        break;
                    case "MouseAction":
                        gesture = MouseLiteral(value) is { } action ? new(action, gesture?.Modifiers ?? AppKeysModifiers.None, IsMouse: true) : null;
                        display = gesture?.Display ?? InCode;
                        break;
                    case "Command":
                        command = CommandOf(value, creation);
                        break;
                }
            AddBinding(creation, AppKeysKind.MouseBinding, gesture, display, command);
        }

        private void AddBinding(BaseObjectCreationExpressionSyntax creation, AppKeysKind kind, AppKeysGesture? gesture, string display, (string Display, string Id) command)
        {
            var type = ClassOf(creation) ?? "";
            var shortName = type[(type.LastIndexOf('.') + 1)..];
            var (line, column) = Position(creation);
            string rootKey = "code:" + type, rootName = shortName, scope = $"{shortName} (code)";
            var ownerIsRoot = true;
            var owner = 0;
            if (Target(creation) is { } target)
            {
                switch (target)
                {
                    case { ClassBinding: { } forClass }:
                        (rootKey, rootName, scope, ownerIsRoot) = ("class:" + forClass, "every " + forClass, $"every {forClass} (class binding)", false);
                        break;
                    case { Receiver: { } receiver }:
                        (scope, ownerIsRoot) = ($"{shortName} › {receiver} (code)", false);
                        break;
                }
                var ownerKey = target.ClassBinding ?? target.Receiver ?? "this";
                if (!_owners.TryGetValue(ownerKey, out owner)) _owners[ownerKey] = owner = _owners.Count + 1;
            }
            scan.Bindings.Add(new()
            {
                Kind = kind, Gesture = gesture, GestureText = display, Command = command.Display.Length == 0 ? InCode : command.Display, CommandId = command.Id,
                Path = scan.Path, Line = line, Column = column, Start = creation.SpanStart, Length = HeadLength(creation), ElementPath = MemberPath(creation),
                RootKey = rootKey, Root = rootName, Scope = scope, Owner = owner, OwnerIsRoot = ownerIsRoot, CodeClass = type,
            });
        }

        private sealed record Destination(string? Receiver, string? ClassBinding);

        /// <summary>
        /// Where a binding goes: <c>InputBindings.Add(…)</c> of this object (no receiver) or of another element (its name), or
        /// <c>CommandManager.RegisterClassInputBinding(typeof(T), …)</c>. Null when it is kept in a variable first.
        /// </summary>
        private static Destination? Target(SyntaxNode creation)
        {
            if (creation.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } list }) return null;
            if (invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "RegisterClassInputBinding" } && list.Arguments.Count == 2
                && list.Arguments[0].Expression is TypeOfExpressionSyntax typeOf)
                return new(null, Rightmost(typeOf.Type));
            if (invocation.Expression is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Add", Expression: var bindings } || LastName(bindings) != "InputBindings")
                return null;
            return bindings is MemberAccessExpressionSyntax { Expression: var receiver } && receiver is not ThisExpressionSyntax ? new(receiver.ToString(), null) : new(null, null);
        }

        private void CommandBinding(BaseObjectCreationExpressionSyntax creation)
        {
            var arguments = Arguments(creation);
            var command = arguments.Count > 0 ? CommandOf(arguments[0], creation) : ("", "");
            foreach (var (name, value) in Initializer(creation))
                if (name == "Command") command = CommandOf(value, creation);
            if (command.Item2.Length == 0) return;
            var (line, column) = Position(creation);
            scan.CommandBindings.Add(new(command.Item2, command.Item1, scan.Path, line, column, creation.SpanStart, HeadLength(creation)) { CodeClass = ClassOf(creation) });
        }

        private void RoutedCommand(BaseObjectCreationExpressionSyntax creation)
        {
            var arguments = Arguments(creation);
            var at = TypeName(creation) == "RoutedUICommand" ? 3 : 2;
            if (arguments.Count <= at || CommandName(creation) is not { } name) return;
            foreach (var made in arguments[at].DescendantNodesAndSelf().OfType<BaseObjectCreationExpressionSyntax>())
            {
                if (_consumed.Contains(made) || GestureKind(made) is null) continue;
                var (gesture, display) = Gesture(made);
                var (line, column) = Position(made);
                scan.CommandGestures.Add(new(name, gesture, display, scan.Path, line, column, made.SpanStart, HeadLength(made)) { CodeClass = ClassOf(creation) });
            }
        }

        // ------------------------------------------------------------------ Reading expressions

        /// <summary>
        /// A gesture expression: a <c>KeyGesture</c> or <c>MouseGesture</c> made here with literal values is read (and a refused one
        /// reported, since its constructor throws); anything else is "set in code".
        /// </summary>
        private (AppKeysGesture? Gesture, string Display) Gesture(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized) expression = parenthesized.Expression;
            if (expression is not BaseObjectCreationExpressionSyntax creation || GestureKind(creation) is not { } kind) return (null, InCode);
            _consumed.Add(creation);
            var arguments = Arguments(creation);
            if (arguments.Count == 0) return (null, InCode);
            var modifiers = arguments.Count > 1 ? ModifiersLiteral(arguments[1]) : AppKeysModifiers.None;
            if (kind == "MouseGesture")
                return MouseLiteral(arguments[0]) is { } action && modifiers is { } mouseModifiers ? Shown(new(action, mouseModifiers, IsMouse: true)) : (null, InCode);
            if (KeyLiteral(arguments[0]) is not { } key || modifiers is not { } keyModifiers) return (null, InCode);
            var gesture = new AppKeysGesture(key, keyModifiers);
            if (!IsValid(key, keyModifiers)) Refused(creation, gesture);
            return Shown(gesture);

            static (AppKeysGesture?, string) Shown(AppKeysGesture gesture) => (gesture, gesture.Display);
        }

        private void Refused(SyntaxNode creation, AppKeysGesture gesture) =>
            Report(AppKeysRules.Refused, "Error", $"WPF refuses {gesture.Display}: {WhyInvalid(gesture.Key, gesture.Modifiers)}. This line throws NotSupportedException when it runs.",
                AppKeysXamlScanner.Fix(gesture.Key, gesture.Modifiers), creation, gesture.Display);

        /// <summary>"KeyGesture" or "MouseGesture" for a gesture made here, written out or with <c>new(…)</c> where only a gesture fits.</summary>
        private static string? GestureKind(BaseObjectCreationExpressionSyntax creation)
        {
            var name = TypeName(creation);
            if (name is "KeyGesture" or "MouseGesture") return name;
            if (creation is not ImplicitObjectCreationExpressionSyntax || name is not null) return null;
            var first = Arguments(creation).FirstOrDefault();
            return first is MemberAccessExpressionSyntax access && LastName(access.Expression) == "MouseAction" ? "MouseGesture"
                : first is MemberAccessExpressionSyntax keyAccess && LastName(keyAccess.Expression) == "Key" ? "KeyGesture" : null;
        }

        /// <summary>The command a binding runs, as shown and as compared.</summary>
        private (string Display, string Id) CommandOf(ExpressionSyntax expression, SyntaxNode at)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized) expression = parenthesized.Expression;
            var text = expression.ToString();
            if (expression is MemberAccessExpressionSyntax access && access.Expression is IdentifierNameSyntax or MemberAccessExpressionSyntax)
            {
                var owner = LastName(access.Expression);
                var member = access.Name.Identifier.ValueText;
                if (AppKeysBuiltIns.Resolve(owner + "." + member) is { } builtIn) return (builtIn, builtIn);
                if (char.IsUpper(owner.FirstOrDefault()) && _commands.Contains(owner + "." + member)) return (owner + "." + member, owner + "." + member);
                if (access.Expression is IdentifierNameSyntax && char.IsUpper(owner.FirstOrDefault())) return (owner + "." + member, owner + "." + member);
            }
            if (expression is IdentifierNameSyntax identifier)
            {
                var type = ClassOf(at);
                var own = type is null ? identifier.Identifier.ValueText : type[(type.LastIndexOf('.') + 1)..] + "." + identifier.Identifier.ValueText;
                if (_commands.Contains(own)) return (own, own);
            }
            return (text, "Code:" + text);
        }

        /// <summary>"AppCommands.Save" for a routed command made in a field, property or assignment of AppCommands.</summary>
        private static string? CommandName(BaseObjectCreationExpressionSyntax creation)
        {
            var type = ClassOf(creation);
            var owner = type is null ? null : type[(type.LastIndexOf('.') + 1)..];
            var name = creation.Parent switch
            {
                EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } => declarator.Identifier.ValueText,
                EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property } => property.Identifier.ValueText,
                ArrowExpressionClauseSyntax { Parent: PropertyDeclarationSyntax property } => property.Identifier.ValueText,
                AssignmentExpressionSyntax { Left: var left } => LastName(left),
                _ => null,
            };
            if (name is null)
            {
                // new RoutedUICommand("Save", "Save", typeof(AppCommands)): the name and owner it was given.
                var arguments = Arguments(creation);
                var at = TypeName(creation) == "RoutedUICommand" ? 1 : 0;
                if (arguments.Count > at && arguments[at] is LiteralExpressionSyntax literal && literal.Token.Value is string text) name = text;
                if (arguments.Count > at + 1 && arguments[at + 1] is TypeOfExpressionSyntax typeOf) owner = Rightmost(typeOf.Type);
            }
            return name is null || owner is null ? null : owner + "." + name;
        }

        private static int? KeyLiteral(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized) expression = parenthesized.Expression;
            return expression is MemberAccessExpressionSyntax access && LastName(access.Expression) == "Key" && TryEnumKey(access.Name.Identifier.ValueText, out var key, out _)
                ? key : null;
        }

        private static AppKeysModifiers? ModifiersLiteral(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized) expression = parenthesized.Expression;
            if (expression is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.BitwiseOrExpression } or)
                return ModifiersLiteral(or.Left) is { } left && ModifiersLiteral(or.Right) is { } right ? left | right : null;
            if (expression is not MemberAccessExpressionSyntax access || LastName(access.Expression) != "ModifierKeys") return null;
            return Enum.TryParse<AppKeysModifiers>(access.Name.Identifier.ValueText, ignoreCase: false, out var modifiers)
                && Enum.IsDefined(modifiers) ? modifiers : null;
        }

        private static int? MouseLiteral(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized) expression = parenthesized.Expression;
            return expression is MemberAccessExpressionSyntax access && LastName(access.Expression) == "MouseAction"
                && TryParseMouseAction(access.Name.Identifier.ValueText, out var action, out _) ? action : null;
        }

        // ------------------------------------------------------------------ Syntax helpers

        private static IReadOnlyList<ExpressionSyntax> Arguments(BaseObjectCreationExpressionSyntax creation) =>
            creation.ArgumentList is { } list ? [.. list.Arguments.Select(argument => argument.Expression)] : [];

        /// <summary>The <c>Name = value</c> assignments of an object initializer, in order.</summary>
        private static IEnumerable<(string Name, ExpressionSyntax Value)> Initializer(BaseObjectCreationExpressionSyntax creation) =>
            creation.Initializer is { RawKind: (int)SyntaxKind.ObjectInitializerExpression } initializer
                ? initializer.Expressions.OfType<AssignmentExpressionSyntax>().Where(assignment => assignment.Left is IdentifierNameSyntax)
                    .Select(assignment => (((IdentifierNameSyntax)assignment.Left).Identifier.ValueText, assignment.Right))
                : [];

        /// <summary>The type made: written out, or for <c>new(…)</c> the declared type of the field, property or variable it goes into.</summary>
        private static string? TypeName(BaseObjectCreationExpressionSyntax creation) => creation switch
        {
            ObjectCreationExpressionSyntax explicitNew => Rightmost(explicitNew.Type),
            ImplicitObjectCreationExpressionSyntax { Parent: EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } } } =>
                Rightmost(declaration.Type),
            ImplicitObjectCreationExpressionSyntax { Parent: EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property } } => Rightmost(property.Type),
            ImplicitObjectCreationExpressionSyntax { Parent: ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } } } =>
                invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Add", Expression: var target } ? LastName(target) switch
                {
                    "InputBindings" => "KeyBinding",
                    "CommandBindings" => "CommandBinding",
                    _ => null,
                } : null,
            _ => null,
        };

        private static string? Rightmost(TypeSyntax type) => type switch
        {
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => null,
        };

        private static string LastName(ExpressionSyntax expression) => expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            _ => "",
        };

        /// <summary>The full name of the class a node is in: namespace and every enclosing type.</summary>
        private static string? ClassOf(SyntaxNode node)
        {
            var parts = new List<string>();
            for (var current = node.Parent; current is not null; current = current.Parent)
                switch (current)
                {
                    case BaseTypeDeclarationSyntax type:
                        parts.Add(type.Identifier.ValueText);
                        break;
                    case BaseNamespaceDeclarationSyntax ns:
                        parts.Add(ns.Name.ToString());
                        break;
                }
            if (parts.Count == 0) return null;
            parts.Reverse();
            return string.Join('.', parts);
        }

        /// <summary>"MainWindow.OnLoaded": the class and member a node is written in.</summary>
        private static string MemberPath(SyntaxNode node)
        {
            var type = ClassOf(node);
            var shortName = type is null ? "" : type[(type.LastIndexOf('.') + 1)..];
            var member = node.Ancestors().FirstOrDefault(ancestor => ancestor is MemberDeclarationSyntax and not BaseTypeDeclarationSyntax) switch
            {
                MethodDeclarationSyntax method => method.Identifier.ValueText,
                ConstructorDeclarationSyntax constructor => constructor.Identifier.ValueText,
                PropertyDeclarationSyntax property => property.Identifier.ValueText,
                FieldDeclarationSyntax field => field.Declaration.Variables.FirstOrDefault()?.Identifier.ValueText,
                _ => null,
            };
            return member is null ? shortName : shortName + "." + member;
        }

        private (int Line, int Column) Position(SyntaxNode node)
        {
            var position = tree.GetLineSpan(node.Span, token).StartLinePosition;
            return (position.Line + 1, position.Character + 1);
        }

        /// <summary>The length of <c>new KeyBinding</c>, or of the whole node when it is short: where the editor puts the selection.</summary>
        private static int HeadLength(SyntaxNode node) => node switch
        {
            ObjectCreationExpressionSyntax creation => creation.Type.Span.End - creation.SpanStart,
            ImplicitObjectCreationExpressionSyntax creation => creation.NewKeyword.Span.Length,
            _ => Math.Min(node.Span.Length, 80),
        };

        private void Report(string id, string severity, string message, string hint, SyntaxNode node, string gesture)
        {
            var (line, column) = Position(node);
            scan.Findings.Add(new(id, severity, message, hint, scan.Path, line, column, node.SpanStart, Math.Max(1, HeadLength(node)))
            {
                RootKey = "code:" + (ClassOf(node) ?? ""), GestureText = gesture,
            });
        }
    }
}
