using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace;

/// <summary>
/// Finds the HTTP a project speaks: outgoing <c>HttpClient</c> calls whose address is a constant, an interpolated string or
/// a concatenation (values become <c>{{variables}}</c>), combined with a <c>BaseAddress</c> set on the same client or in
/// its named or typed registration; Refit-style interface methods; and ASP.NET Core controller actions and minimal API
/// endpoints with their route prefixes. A call is only reported when the compiler confirms it is an HttpClient's, so an
/// unrelated <c>GetAsync</c> is left alone; ASP.NET Core and Refit attributes are also recognised by name when the
/// project's references are not resolved.
/// </summary>
public static class HttpCallFinder
{
    public const string BaseUrl = "{{baseUrl}}";
    private const int MaxFollow = 4;
    private const int MaxCodeLength = 160;

    private static readonly Dictionary<string, string> ClientMethods = new(StringComparer.Ordinal)
    {
        ["GetAsync"] = "GET", ["GetStringAsync"] = "GET", ["GetStreamAsync"] = "GET", ["GetByteArrayAsync"] = "GET", ["GetFromJsonAsync"] = "GET", ["GetFromJsonAsAsyncEnumerable"] = "GET",
        ["PostAsync"] = "POST", ["PostAsJsonAsync"] = "POST", ["PutAsync"] = "PUT", ["PutAsJsonAsync"] = "PUT", ["PatchAsync"] = "PATCH", ["PatchAsJsonAsync"] = "PATCH",
        ["DeleteAsync"] = "DELETE", ["DeleteFromJsonAsync"] = "DELETE",
    };

    private static readonly Dictionary<string, string> MapMethods = new(StringComparer.Ordinal)
    { ["MapGet"] = "GET", ["MapPost"] = "POST", ["MapPut"] = "PUT", ["MapDelete"] = "DELETE", ["MapPatch"] = "PATCH", ["MapMethods"] = "" };

    private static readonly Dictionary<string, string> ActionAttributes = new(StringComparer.Ordinal)
    { ["HttpGet"] = "GET", ["HttpPost"] = "POST", ["HttpPut"] = "PUT", ["HttpDelete"] = "DELETE", ["HttpPatch"] = "PATCH", ["HttpHead"] = "HEAD", ["HttpOptions"] = "OPTIONS" };

    private static readonly Dictionary<string, string> RefitAttributes = new(StringComparer.Ordinal)
    { ["Get"] = "GET", ["Post"] = "POST", ["Put"] = "PUT", ["Delete"] = "DELETE", ["Patch"] = "PATCH", ["Head"] = "HEAD", ["Options"] = "OPTIONS" };

    /// <summary>The project's calls and endpoints in source order, at most <paramref name="max"/>.</summary>
    /// <param name="skip">Files not to read, such as generated ones.</param>
    public static async Task<IReadOnlyList<HttpCallEntry>> FindAsync(Project project, int max, Func<string, bool>? skip = null, CancellationToken cancellationToken = default)
    {
        if (project.Language != LanguageNames.CSharp || max <= 0) return [];
        var trees = new List<(SyntaxTree Tree, SyntaxNode Root, string Path)>();
        foreach (var document in project.Documents)
        {
            if (document.FilePath is not { } path || skip?.Invoke(path) == true) continue;
            cancellationToken.ThrowIfCancellationRequested();
            if (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is { } root && MayMatter(root)) trees.Add((root.SyntaxTree, root, path));
        }
        if (trees.Count == 0 || await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is not { } compilation) return [];
        var bases = new BaseAddresses();
        foreach (var (tree, root, _) in trees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (root.DescendantTokens().Any(token => token.ValueText is "BaseAddress")) bases.Collect(root, compilation.GetSemanticModel(tree), cancellationToken);
        }
        var found = new List<HttpCallEntry>();
        var context = new Context(project.FilePath ?? "", project.Name, bases, found, max);
        foreach (var (tree, root, path) in trees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (found.Count >= max) break;
            Scan(root, compilation.GetSemanticModel(tree), path, context, cancellationToken);
        }
        return found;
    }

    private sealed record Context(string ProjectPath, string ProjectName, BaseAddresses Bases, List<HttpCallEntry> Found, int Max);

    // Most files have nothing to report: a look at the names in them is enough to pass them by.
    private static bool MayMatter(SyntaxNode root) => root.DescendantTokens().Any(token => token.IsKind(SyntaxKind.IdentifierToken)
        && (ClientMethods.ContainsKey(token.ValueText) || MapMethods.ContainsKey(token.ValueText) || ActionAttributes.ContainsKey(token.ValueText)
            || RefitAttributes.ContainsKey(token.ValueText) || token.ValueText is "HttpRequestMessage" or "Route" or "BaseAddress"));

    private static void Scan(SyntaxNode root, SemanticModel model, string path, Context context, CancellationToken cancellationToken)
    {
        foreach (var node in root.DescendantNodes())
        {
            if (context.Found.Count >= context.Max) return;
            switch (node)
            {
                case InvocationExpressionSyntax invocation when NameOf(invocation.Expression) is { } name:
                    if (ClientMethods.TryGetValue(name, out var verb)) ClientCall(invocation, verb, model, path, context, cancellationToken);
                    else if (MapMethods.TryGetValue(name, out var mapVerb)) MinimalApi(invocation, name, mapVerb, model, path, context, cancellationToken);
                    break;
                case BaseObjectCreationExpressionSyntax creation when creation.ArgumentList is { Arguments.Count: >= 2 } && IsRequestMessage(creation, model, cancellationToken):
                    RequestMessage(creation, model, path, context, cancellationToken);
                    break;
                case ClassDeclarationSyntax type when IsController(type, model, cancellationToken):
                    Controller(type, model, path, context, cancellationToken);
                    break;
                case InterfaceDeclarationSyntax contract:
                    ClientInterface(contract, model, path, context, cancellationToken);
                    break;
            }
        }
    }

    // ------------------------------------------------------------------ HttpClient

    private static void ClientCall(InvocationExpressionSyntax invocation, string method, SemanticModel model, string path, Context context, CancellationToken cancellationToken)
    {
        // Only an HttpClient's own methods and the System.Net.Http.Json extensions: a repository's GetAsync is not a request.
        if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol symbol) return;
        var declaring = (symbol.ReducedFrom ?? symbol).ContainingType;
        if (!IsType(declaring, "System.Net.Http", "HttpClient") && !IsType(declaring, "System.Net.Http.Json", "HttpClientJsonExtensions")) return;
        var address = AddressArgument(invocation.ArgumentList, symbol);
        if (address is null || Template(address, model, cancellationToken) is not { } template) return;
        var receiver = invocation.Expression is MemberAccessExpressionSyntax access ? access.Expression : null;
        Add(context, HttpCallKind.ClientCall, method, Combine(context.Bases.For(receiver, model, cancellationToken), template), NameFor(invocation, method, template), path, invocation,
            invocation.Expression is MemberAccessExpressionSyntax named ? named.Name : invocation.Expression);
    }

    // new HttpRequestMessage(HttpMethod.Post, "orders"): the request SendAsync later sends.
    private static void RequestMessage(BaseObjectCreationExpressionSyntax creation, SemanticModel model, string path, Context context, CancellationToken cancellationToken)
    {
        var arguments = creation.ArgumentList!.Arguments;
        var method = arguments[0].Expression switch
        {
            MemberAccessExpressionSyntax { Name.Identifier.ValueText: var name } when name is "Get" or "Post" or "Put" or "Delete" or "Patch" or "Head" or "Options" => name.ToUpperInvariant(),
            ObjectCreationExpressionSyntax { ArgumentList.Arguments: [var verb] } when model.GetConstantValue(verb.Expression, cancellationToken) is { HasValue: true, Value: string text } => text.ToUpperInvariant(),
            _ => null,
        };
        if (method is null || Template(arguments[1].Expression, model, cancellationToken) is not { } template) return;
        // The client that sends it is not known here; a base address only joins when the request names a whole address.
        Add(context, HttpCallKind.ClientCall, method, Combine(null, template), NameFor(creation, method, template), path, creation, creation);
    }

    private static bool IsRequestMessage(BaseObjectCreationExpressionSyntax creation, SemanticModel model, CancellationToken cancellationToken) =>
        (creation is not ObjectCreationExpressionSyntax { Type: var type } || type.ToString().EndsWith("HttpRequestMessage", StringComparison.Ordinal))
        && model.GetSymbolInfo(creation, cancellationToken).Symbol is IMethodSymbol { ContainingType: var created } && IsType(created, "System.Net.Http", "HttpRequestMessage");

    private static ExpressionSyntax? AddressArgument(ArgumentListSyntax list, IMethodSymbol method)
    {
        foreach (var argument in list.Arguments)
            if (argument.NameColon?.Name.Identifier.ValueText is "requestUri") return argument.Expression;
        // Extension methods called as such have the client as their first argument.
        var first = method.ReducedFrom is null && method.IsExtensionMethod ? 1 : 0;
        if (list.Arguments.Count <= first || list.Arguments[first].NameColon is not null) return null;
        var parameter = method.Parameters.ElementAtOrDefault(first);
        return parameter is null || parameter.Name is "requestUri" || parameter.Type.Name is "String" or "Uri" ? list.Arguments[first].Expression : null;
    }

    /// <summary>Where a client sends relative addresses: a BaseAddress set on it, or on its named or typed registration.</summary>
    private sealed class BaseAddresses
    {
        private readonly Dictionary<ISymbol, string> _symbols = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeSymbol, string> _typed = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<string, string> _named = new(StringComparer.Ordinal);

        public void Collect(SyntaxNode root, SemanticModel model, CancellationToken cancellationToken)
        {
            foreach (var assignment in root.DescendantNodes().OfType<AssignmentExpressionSyntax>())
            {
                if (assignment.Left is not (MemberAccessExpressionSyntax { Name.Identifier.ValueText: "BaseAddress" } or IdentifierNameSyntax { Identifier.ValueText: "BaseAddress" })) continue;
                if (AddressOf(assignment.Right, model, cancellationToken) is not { } address) continue;
                // client.BaseAddress = …: that client. new HttpClient { BaseAddress = … }: whatever the new client is stored in.
                ISymbol? target = assignment.Left is MemberAccessExpressionSyntax member ? model.GetSymbolInfo(member.Expression, cancellationToken).Symbol : StoredIn(assignment, model, cancellationToken);
                if (target is ILocalSymbol or IFieldSymbol or IPropertySymbol or IParameterSymbol) _symbols.TryAdd(target, address);
                // services.AddHttpClient<GitHubClient>(c => c.BaseAddress = …) and AddHttpClient("github", c => …).
                if (Registration(assignment) is not { } registration) continue;
                if (registration.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax { TypeArgumentList.Arguments: { Count: > 0 } types } })
                {
                    if (model.GetTypeInfo(types[^1], cancellationToken).Type is { } typed) _typed.TryAdd(typed, address);
                    if (types.Count == 2 && model.GetTypeInfo(types[0], cancellationToken).Type is { } contract) _typed.TryAdd(contract, address);
                }
                else if (registration.ArgumentList.Arguments.FirstOrDefault() is { } first && model.GetConstantValue(first.Expression, cancellationToken) is { HasValue: true, Value: string name })
                    _named.TryAdd(name, address);
            }
        }

        public string? For(ExpressionSyntax? receiver, SemanticModel model, CancellationToken cancellationToken)
        {
            if (receiver is null) return null;
            var symbol = model.GetSymbolInfo(receiver, cancellationToken).Symbol;
            if (symbol is not null && _symbols.TryGetValue(symbol.OriginalDefinition, out var own)) return own;
            if (symbol is not null && _symbols.TryGetValue(symbol, out own)) return own;
            // A typed client: the HttpClient handed to the class the registration names.
            if (symbol is IFieldSymbol or IPropertySymbol or IParameterSymbol && Enclosing(receiver, model, cancellationToken) is { } type)
                for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
                    if (_typed.TryGetValue(current, out var typed)) return typed;
            // factory.CreateClient("github"), directly or through a local.
            var creation = receiver as InvocationExpressionSyntax ?? (symbol is ILocalSymbol local ? Initializer(local, cancellationToken) as InvocationExpressionSyntax : null);
            if (creation is { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CreateClient" } } && creation.ArgumentList.Arguments.FirstOrDefault() is { } argument
                && model.GetConstantValue(argument.Expression, cancellationToken) is { HasValue: true, Value: string name } && _named.TryGetValue(name, out var named)) return named;
            return null;
        }

        private static INamedTypeSymbol? Enclosing(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken) =>
            node.FirstAncestorOrSelf<TypeDeclarationSyntax>() is { } declaration ? model.GetDeclaredSymbol(declaration, cancellationToken) : null;

        // The AddHttpClient call whose configuration lambda the assignment is in, if it is in one.
        private static InvocationExpressionSyntax? Registration(SyntaxNode node) => node.Ancestors().TakeWhile(ancestor => ancestor is not MemberDeclarationSyntax).OfType<InvocationExpressionSyntax>()
            .FirstOrDefault(invocation => invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddHttpClient" });

        private static ISymbol? StoredIn(AssignmentExpressionSyntax initializer, SemanticModel model, CancellationToken cancellationToken)
        {
            if (initializer.Parent is not InitializerExpressionSyntax { Parent: BaseObjectCreationExpressionSyntax creation }) return null;
            return creation.Parent switch
            {
                EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } => model.GetDeclaredSymbol(declarator, cancellationToken),
                AssignmentExpressionSyntax assignment when assignment.Right == creation => model.GetSymbolInfo(assignment.Left, cancellationToken).Symbol,
                _ => null,
            };
        }

        private static string? AddressOf(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken)
        {
            var template = Template(expression, model, cancellationToken);
            return template is null || !template.Contains("://", StringComparison.Ordinal) && !template.StartsWith("{{", StringComparison.Ordinal) ? null : template;
        }
    }

    /// <summary>Joins a relative address to a base address as HttpClient does; one with no base starts with {{baseUrl}}.</summary>
    internal static string Combine(string? baseAddress, string address)
    {
        if (address.Contains("://", StringComparison.Ordinal) || address.StartsWith("{{", StringComparison.Ordinal)) return address;
        if (baseAddress is null) return BaseUrl + "/" + address.TrimStart('/');
        if (address.StartsWith('/'))
        {
            var scheme = baseAddress.IndexOf("://", StringComparison.Ordinal);
            var pathStart = scheme < 0 ? -1 : baseAddress.IndexOf('/', scheme + 3);
            return (pathStart < 0 ? baseAddress : baseAddress[..pathStart]) + address;
        }
        if (baseAddress.EndsWith('/')) return baseAddress + address;
        var lastSlash = baseAddress.LastIndexOf('/');
        var schemeEnd = baseAddress.IndexOf("://", StringComparison.Ordinal);
        return (lastSlash > schemeEnd + 2 && schemeEnd >= 0 ? baseAddress[..(lastSlash + 1)] : baseAddress + "/") + address;
    }

    // ------------------------------------------------------------------ addresses as templates

    /// <summary>
    /// The address an expression makes: constants as they are, interpolation holes and other values as {{name}}. Null
    /// when nothing of it is known, such as an address that is only a parameter.
    /// </summary>
    internal static string? Template(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken, int depth = 0)
    {
        var text = new StringBuilder();
        var known = Append(text, expression, model, cancellationToken, depth);
        return known ? text.ToString() : null;
    }

    // True when some of the text is literal; holes alone tell nothing about where the call goes.
    private static bool Append(StringBuilder text, ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken, int depth)
    {
        if (model.GetConstantValue(expression, cancellationToken) is { HasValue: true, Value: string constant })
        {
            text.Append(constant);
            return constant.Length > 0;
        }
        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return Append(text, parenthesized.Expression, model, cancellationToken, depth);
            case InterpolatedStringExpressionSyntax interpolated:
                var literal = false;
                foreach (var part in interpolated.Contents)
                {
                    if (part is InterpolatedStringTextSyntax piece)
                    {
                        text.Append(piece.TextToken.ValueText);
                        literal |= piece.TextToken.ValueText.Length > 0;
                    }
                    else if (part is InterpolationSyntax hole)
                    {
                        if (model.GetConstantValue(hole.Expression, cancellationToken) is { HasValue: true, Value: { } value })
                        {
                            text.Append(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
                            literal = true;
                        }
                        else text.Append("{{").Append(VariableName(hole.Expression)).Append("}}");
                    }
                }
                return literal;
            case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } sum:
                var left = Append(text, sum.Left, model, cancellationToken, depth);
                return Append(text, sum.Right, model, cancellationToken, depth) | left;
            case BaseObjectCreationExpressionSyntax { ArgumentList.Arguments: [var first, ..] } creation when IsUri(creation, model, cancellationToken):
                return Append(text, first.Expression, model, cancellationToken, depth);
            case IdentifierNameSyntax identifier when depth < MaxFollow && model.GetSymbolInfo(identifier, cancellationToken).Symbol is ILocalSymbol local
                && Initializer(local, cancellationToken) is { } initializer && initializer.SyntaxTree == expression.SyntaxTree && !IsReassigned(local, identifier, model, cancellationToken):
                var start = text.Length;
                if (Append(text, initializer, model, cancellationToken, depth + 1)) return true;
                text.Length = start;
                break;
        }
        text.Append("{{").Append(VariableName(expression)).Append("}}");
        return false;
    }

    private static bool IsUri(BaseObjectCreationExpressionSyntax creation, SemanticModel model, CancellationToken cancellationToken) =>
        model.GetSymbolInfo(creation, cancellationToken).Symbol is IMethodSymbol { ContainingType: var type } && IsType(type, "System", "Uri");

    private static ExpressionSyntax? Initializer(ILocalSymbol local, CancellationToken cancellationToken) =>
        local.DeclaringSyntaxReferences.Length == 1 && local.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken) is VariableDeclaratorSyntax { Initializer.Value: var value } ? value : null;

    // A local given another value before it is used is not followed: which value reaches the call depends on the path taken.
    private static bool IsReassigned(ILocalSymbol local, SyntaxNode use, SemanticModel model, CancellationToken cancellationToken)
    {
        var body = use.FirstAncestorOrSelf<MemberDeclarationSyntax>() ?? use.SyntaxTree.GetRoot(cancellationToken);
        return body.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assignment => assignment.Left is IdentifierNameSyntax name && name.Identifier.ValueText == local.Name
            && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name, cancellationToken).Symbol, local));
    }

    /// <summary>A variable name for a value the code fills in: the name it has there, in camel case.</summary>
    internal static string VariableName(ExpressionSyntax expression)
    {
        var name = expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            MemberAccessExpressionSyntax member => member.Expression is IdentifierNameSyntax owner && member.Name.Identifier.ValueText is "Id" or "Name" or "Key" or "Value"
                ? owner.Identifier.ValueText + member.Name.Identifier.ValueText : member.Name.Identifier.ValueText,
            InvocationExpressionSyntax { Expression: var target } => target is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ToString" } call ? VariableName(call.Expression) : VariableName(target),
            ElementAccessExpressionSyntax { ArgumentList.Arguments: [var key] } when key.Expression is LiteralExpressionSyntax literal => literal.Token.ValueText,
            ConditionalAccessExpressionSyntax conditional => VariableName(conditional.Expression),
            CastExpressionSyntax cast => VariableName(cast.Expression),
            _ => "value",
        };
        var clean = new string(name.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray()).TrimStart('_');
        return clean.Length == 0 ? "value" : char.ToLowerInvariant(clean[0]) + clean[1..];
    }

    // ------------------------------------------------------------------ Refit-style interfaces

    private static void ClientInterface(InterfaceDeclarationSyntax contract, SemanticModel model, string path, Context context, CancellationToken cancellationToken)
    {
        foreach (var method in contract.Members.OfType<MethodDeclarationSyntax>())
            foreach (var attribute in method.AttributeLists.SelectMany(list => list.Attributes))
            {
                if (!RefitAttributes.TryGetValue(AttributeName(attribute), out var verb) || !IsFrom(attribute, model, "Refit", cancellationToken)) continue;
                if (attribute.ArgumentList?.Arguments.FirstOrDefault() is not { } argument || model.GetConstantValue(argument.Expression, cancellationToken) is not { HasValue: true, Value: string route }) continue;
                var template = Combine(null, Route(route));
                Add(context, HttpCallKind.ClientInterface, verb, template, contract.Identifier.ValueText + "." + method.Identifier.ValueText, path, method, method.Identifier);
            }
    }

    // ------------------------------------------------------------------ ASP.NET Core controllers

    private static bool IsController(ClassDeclarationSyntax type, SemanticModel model, CancellationToken cancellationToken)
    {
        if (type.Modifiers.Any(SyntaxKind.AbstractKeyword) || type.Modifiers.Any(SyntaxKind.StaticKeyword)) return false;
        if (type.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => AttributeName(attribute) is "ApiController" or "Controller" && IsFrom(attribute, model, "Microsoft.AspNetCore.Mvc", cancellationToken))) return true;
        if (!type.Identifier.ValueText.EndsWith("Controller", StringComparison.Ordinal)) return false;
        // Named like a controller: it must also have an action attribute or derive from a controller base.
        return type.BaseList?.Types.Any(baseType => baseType.Type.ToString() is var name && (name.EndsWith("Controller", StringComparison.Ordinal) || name.EndsWith("ControllerBase", StringComparison.Ordinal))) == true
            || type.Members.OfType<MethodDeclarationSyntax>().Any(method => method.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => ActionAttributes.ContainsKey(AttributeName(attribute))));
    }

    private static void Controller(ClassDeclarationSyntax type, SemanticModel model, string path, Context context, CancellationToken cancellationToken)
    {
        var controller = type.Identifier.ValueText;
        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["controller"] = controller.EndsWith("Controller", StringComparison.Ordinal) && controller.Length > 10 ? controller[..^10] : controller };
        var classAttributes = type.AttributeLists.SelectMany(list => list.Attributes).ToList();
        if (classAttributes.FirstOrDefault(attribute => AttributeName(attribute) == "Area") is { ArgumentList.Arguments: [var area] } && model.GetConstantValue(area.Expression, cancellationToken) is { HasValue: true, Value: string areaName })
            tokens["area"] = areaName;
        var prefixes = classAttributes.Where(attribute => AttributeName(attribute) == "Route").Select(attribute => RouteArgument(attribute, model, cancellationToken)).OfType<string>().ToList();
        // A route the controller inherits from a base class, when the compiler can see it.
        if (prefixes.Count == 0 && model.GetDeclaredSymbol(type, cancellationToken)?.BaseType is { } inherited)
            for (var current = inherited; current is not null && prefixes.Count == 0; current = current.BaseType)
                prefixes.AddRange(current.GetAttributes().Where(attribute => attribute.AttributeClass?.Name is "RouteAttribute").Select(attribute => attribute.ConstructorArguments.FirstOrDefault().Value as string).OfType<string>());
        if (prefixes.Count == 0) prefixes.Add("");
        foreach (var method in type.Members.OfType<MethodDeclarationSyntax>())
        {
            if (!method.Modifiers.Any(SyntaxKind.PublicKeyword) || method.Modifiers.Any(SyntaxKind.StaticKeyword)) continue;
            var attributes = method.AttributeLists.SelectMany(list => list.Attributes).ToList();
            if (attributes.Any(attribute => AttributeName(attribute) == "NonAction")) continue;
            var verbs = attributes.Where(attribute => ActionAttributes.ContainsKey(AttributeName(attribute)) && IsFrom(attribute, model, "Microsoft.AspNetCore.Mvc", cancellationToken)).ToList();
            if (verbs.Count == 0) continue;
            var methodRoutes = attributes.Where(attribute => AttributeName(attribute) == "Route").Select(attribute => RouteArgument(attribute, model, cancellationToken)).OfType<string>().ToList();
            var action = method.Identifier.ValueText.EndsWith("Async", StringComparison.Ordinal) && method.Identifier.ValueText.Length > 5 ? method.Identifier.ValueText[..^5] : method.Identifier.ValueText;
            foreach (var verbAttribute in verbs)
            {
                var verb = ActionAttributes[AttributeName(verbAttribute)];
                var own = RouteArgument(verbAttribute, model, cancellationToken);
                List<string> templates = own is not null ? [own] : methodRoutes.Count > 0 ? methodRoutes : [""];
                foreach (var template in templates)
                    foreach (var prefix in prefixes)
                    {
                        var route = template.StartsWith('/') || template.StartsWith("~/", StringComparison.Ordinal) ? template.TrimStart('~') : Join(prefix, template);
                        var withTokens = ReplaceTokens(route, tokens, action);
                        Add(context, HttpCallKind.ControllerAction, verb, Combine(null, Route(withTokens)), controller + "." + method.Identifier.ValueText, path, method, method.Identifier);
                        if (context.Found.Count >= context.Max) return;
                    }
            }
        }
    }

    private static string? RouteArgument(AttributeSyntax attribute, SemanticModel model, CancellationToken cancellationToken)
    {
        if (attribute.ArgumentList is null) return null;
        var argument = attribute.ArgumentList.Arguments.FirstOrDefault(item => item.NameEquals?.Name.Identifier.ValueText is "Template" || item.NameColon?.Name.Identifier.ValueText is "template")
            ?? attribute.ArgumentList.Arguments.FirstOrDefault(item => item.NameEquals is null && item.NameColon is null);
        return argument is not null && model.GetConstantValue(argument.Expression, cancellationToken) is { HasValue: true, Value: string route } ? route : null;
    }

    private static string ReplaceTokens(string route, Dictionary<string, string> tokens, string action)
    {
        var text = new StringBuilder();
        for (var i = 0; i < route.Length; i++)
        {
            // [[ and ]] are a literal bracket.
            if (route[i] == '[' && i + 1 < route.Length && route[i + 1] == '[')
            {
                text.Append('[');
                i++;
                continue;
            }
            if (route[i] == ']' && i + 1 < route.Length && route[i + 1] == ']')
            {
                text.Append(']');
                i++;
                continue;
            }
            var end = route[i] == '[' ? route.IndexOf(']', i) : -1;
            if (end < 0)
            {
                text.Append(route[i]);
                continue;
            }
            var token = route[(i + 1)..end];
            text.Append(token.Equals("action", StringComparison.OrdinalIgnoreCase) ? action : tokens.TryGetValue(token, out var value) ? value : "{" + token + "}");
            i = end;
        }
        return text.ToString();
    }

    // ------------------------------------------------------------------ minimal APIs

    private static void MinimalApi(InvocationExpressionSyntax invocation, string name, string verb, SemanticModel model, string path, Context context, CancellationToken cancellationToken)
    {
        if (invocation.Expression is not MemberAccessExpressionSyntax access || invocation.ArgumentList.Arguments.Count < 2) return;
        // When the compiler knows the method it must be ASP.NET Core's; when it does not, the name and a constant route are enough.
        var symbol = model.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol;
        if (symbol is not null && !InNamespace(symbol.ContainingType, "Microsoft.AspNetCore")) return;
        if (model.GetConstantValue(invocation.ArgumentList.Arguments[0].Expression, cancellationToken) is not { HasValue: true, Value: string pattern }) return;
        if (name == "MapMethods")
        {
            verb = invocation.ArgumentList.Arguments[1].Expression.DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>().Select(literal => literal.Token.ValueText).FirstOrDefault(text => text.Length > 0)?.ToUpperInvariant() ?? "";
            if (verb.Length == 0) return;
        }
        var prefix = GroupPrefix(access.Expression, model, cancellationToken, 0);
        Add(context, HttpCallKind.MinimalApi, verb, Combine(null, Route(Join(prefix, pattern))), verb + " " + Route(Join(prefix, pattern)), path, invocation, access.Name);
    }

    // app.MapGroup("/api").MapGroup("/v1"), directly or through locals, and the calls such as WithTags that return the group.
    private static string GroupPrefix(ExpressionSyntax receiver, SemanticModel model, CancellationToken cancellationToken, int depth)
    {
        if (depth > MaxFollow * 2) return "";
        switch (receiver)
        {
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "MapGroup" } group } call
                when call.ArgumentList.Arguments.FirstOrDefault() is { } argument && model.GetConstantValue(argument.Expression, cancellationToken) is { HasValue: true, Value: string prefix }:
                return Join(GroupPrefix(group.Expression, model, cancellationToken, depth + 1), prefix);
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax other }:
                return GroupPrefix(other.Expression, model, cancellationToken, depth + 1);
            case IdentifierNameSyntax identifier when model.GetSymbolInfo(identifier, cancellationToken).Symbol is ILocalSymbol local && Initializer(local, cancellationToken) is { } initializer:
                return GroupPrefix(initializer, model, cancellationToken, depth + 1);
            default:
                return "";
        }
    }

    // ------------------------------------------------------------------ shared

    /// <summary>A route as a request address: constraints, defaults and catch-alls dropped from its parameters.</summary>
    internal static string Route(string route)
    {
        var text = new StringBuilder(route.Length);
        for (var i = 0; i < route.Length; i++)
        {
            var end = route[i] == '{' && (i + 1 >= route.Length || route[i + 1] != '{') ? route.IndexOf('}', i) : -1;
            if (end < 0)
            {
                text.Append(route[i]);
                continue;
            }
            var name = route[(i + 1)..end].TrimStart('*');
            var cut = name.IndexOfAny([':', '=', '?']);
            text.Append('{').Append(cut >= 0 ? name[..cut] : name).Append('}');
            i = end;
        }
        return text.ToString();
    }

    private static string Join(string prefix, string route)
    {
        prefix = prefix.Trim().TrimEnd('/');
        route = route.Trim().TrimStart('/');
        return prefix.Length == 0 ? "/" + route : route.Length == 0 ? EnsureSlash(prefix) : EnsureSlash(prefix) + "/" + route;
        static string EnsureSlash(string text) => text.StartsWith('/') ? text : "/" + text;
    }

    private static void Add(Context context, HttpCallKind kind, string method, string url, string name, string path, SyntaxNode node, SyntaxNodeOrToken at)
    {
        if (context.Found.Count >= context.Max) return;
        var place = at.GetLocation()!.GetLineSpan().StartLinePosition;
        var code = string.Join(" ", node.ToString().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (code.Length > MaxCodeLength) code = code[..MaxCodeLength] + "…";
        context.Found.Add(new HttpCallEntry(kind, method, url, name, context.ProjectPath, context.ProjectName, path, place.Line + 1, place.Character + 1, code));
    }

    private static string NameFor(SyntaxNode node, string method, string template)
    {
        var type = node.FirstAncestorOrSelf<BaseTypeDeclarationSyntax>()?.Identifier.ValueText;
        var memberName = node.Ancestors().FirstOrDefault(ancestor => ancestor is BaseMethodDeclarationSyntax or PropertyDeclarationSyntax) switch
        {
            MethodDeclarationSyntax declared => declared.Identifier.ValueText,
            PropertyDeclarationSyntax property => property.Identifier.ValueText,
            ConstructorDeclarationSyntax => "constructor",
            _ => null,
        };
        return type is not null && memberName is not null ? type + "." + memberName : method + " " + template;
    }

    private static string? NameOf(ExpressionSyntax expression) => expression switch
    {
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        GenericNameSyntax generic => generic.Identifier.ValueText,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
        _ => null,
    };

    private static string AttributeName(AttributeSyntax attribute)
    {
        var name = attribute.Name switch { QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText, AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText, SimpleNameSyntax simple => simple.Identifier.ValueText, _ => attribute.Name.ToString() };
        return name.EndsWith("Attribute", StringComparison.Ordinal) && name.Length > 9 ? name[..^9] : name;
    }

    // An attribute the compiler resolved must come from the expected library; one it could not resolve is taken by its name.
    private static bool IsFrom(AttributeSyntax attribute, SemanticModel model, string space, CancellationToken cancellationToken)
    {
        var type = model.GetTypeInfo(attribute, cancellationToken).Type;
        return type is null or IErrorTypeSymbol || type.TypeKind == TypeKind.Error || InNamespace(type, space);
    }

    private static bool InNamespace(ITypeSymbol? type, string space)
    {
        var name = type?.ContainingNamespace?.ToDisplayString() ?? "";
        return name == space || name.StartsWith(space + ".", StringComparison.Ordinal);
    }

    private static bool IsType(ITypeSymbol? type, string space, string name) => type is not null && type.Name == name && type.ContainingNamespace?.ToDisplayString() == space;
}
