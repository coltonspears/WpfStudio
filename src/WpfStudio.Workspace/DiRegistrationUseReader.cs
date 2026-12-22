using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.DiRegistrationTypes;

namespace WpfStudio.Workspace;

/// <summary>
/// Finds what asks for services in one C# document: constructor parameters, GetService calls, keyed parameters, typeof and generic
/// calls naming a registered type. Only syntax that names a registered type by its simple name is bound, so most of a solution is
/// only walked, not compiled.
/// </summary>
internal sealed class DiRegistrationUseReader(SemanticModel model, IReadOnlySet<string> names, IReadOnlyList<TextSpan> registrationSpans, CancellationToken cancellationToken)
{
    private static readonly HashSet<string> ResolveMethods = ["GetService", "GetRequiredService", "GetKeyedService", "GetRequiredKeyedService", "GetServices", "GetKeyedServices"];

    public List<DiRegistrationFoundUse> Uses { get; } = [];
    /// <summary>Generic methods that resolve their own type parameter, such as <c>NavigateTo&lt;T&gt;() =&gt; provider.GetRequiredService&lt;T&gt;()</c>.</summary>
    public List<(IMethodSymbol Method, int Ordinal)> Resolvers { get; } = [];
    /// <summary>Generic calls that name a registered type, which count as uses when their method resolves it.</summary>
    public List<(IMethodSymbol Method, Location Location, string Display)> GenericCalls { get; } = [];
    /// <summary>GetService calls whose type is a variable: any service may be resolved there.</summary>
    public List<Location> DynamicResolutions { get; } = [];

    public void Read(SyntaxNode root)
    {
        foreach (var node in root.DescendantNodes())
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (node)
            {
                case ParameterSyntax { Parent: ParameterListSyntax { Parent: ConstructorDeclarationSyntax or TypeDeclarationSyntax }, Type: { } type } parameter when Mentions(type):
                    ReadParameter(parameter);
                    break;
                case InvocationExpressionSyntax invocation when NameOf(invocation) is { } name:
                    if (ResolveMethods.Contains(name.Identifier.ValueText)) ReadResolve(invocation, name);
                    else if (name is GenericNameSyntax generic && generic.TypeArgumentList.Arguments.Any(Mentions) && !InRegistration(invocation.Span)) ReadGeneric(invocation);
                    break;
                case TypeOfExpressionSyntax typeOf when Mentions(typeOf.Type) && !InRegistration(typeOf.Span) && !InResolveCall(typeOf):
                    if (model.GetTypeInfo(typeOf.Type, cancellationToken).Type is { TypeKind: not TypeKind.Error } named)
                        Uses.Add(new(named, DiRegistrationUseKinds.TypeOf, typeOf.ToString(), typeOf.GetLocation(), null));
                    break;
            }
        }
    }

    private void ReadParameter(ParameterSyntax syntax)
    {
        if (model.GetDeclaredSymbol(syntax, cancellationToken) is not IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } constructor } parameter) return;
        if (parameter.GetAttributes().Any(attribute => attribute.AttributeClass?.Name == "ServiceKeyAttribute")) return;
        var key = KeyedServiceKey(parameter);
        var display = $"{Display(constructor.ContainingType)}({Display(parameter.Type)} {parameter.Name})";
        Uses.Add(new(parameter.Type, DiRegistrationUseKinds.Constructor, display, syntax.Identifier.GetLocation(), key));
        if (EnumerableElement(parameter.Type) is { } element) Uses.Add(new(element, DiRegistrationUseKinds.Constructor, display, syntax.Identifier.GetLocation(), key));
    }

    /// <summary>The key of a <c>[FromKeyedServices(key)]</c> parameter, or null for one without it.</summary>
    public static DiRegistrationKeyInfo? KeyedServiceKey(IParameterSymbol parameter)
    {
        var attribute = parameter.GetAttributes().FirstOrDefault(attribute => attribute.AttributeClass is { Name: "FromKeyedServicesAttribute" } type && Namespace(type) == DependencyInjection);
        if (attribute is null) return null;
        if (attribute.ConstructorArguments.Length == 0) return new("(the service's own key)", null);
        var value = attribute.ConstructorArguments[0];
        var text = attribute.ApplicationSyntaxReference?.GetSyntax() is AttributeSyntax { ArgumentList.Arguments: [var first, ..] } ? first.Expression.ToString() : value.Value?.ToString() ?? "null";
        return value.Kind == TypedConstantKind.Error ? new(text, null) : new(text, DiRegistrationReader.KeyIdentity(value.Type, value.Value));
    }

    private void ReadResolve(InvocationExpressionSyntax invocation, SimpleNameSyntax name)
    {
        if (model.GetOperation(invocation, cancellationToken) is not IInvocationOperation { TargetMethod: var method } operation) return;
        var container = method.ContainingType;
        bool provider = Namespace(method).StartsWith(DependencyInjection, StringComparison.Ordinal) || container.Name == "Ioc"
            || IsNamed(container, "System", "IServiceProvider") || container.AllInterfaces.Any(type => IsNamed(type, "System", "IServiceProvider"));
        if (!provider) return;
        ITypeSymbol? type = method.TypeArguments.FirstOrDefault();
        var typeArgument = operation.Arguments.FirstOrDefault(argument => IsSystemType(argument.Parameter?.Type));
        if (type is null && typeArgument is not null)
        {
            var value = typeArgument.Value;
            while (value is IConversionOperation conversion) value = conversion.Operand;
            type = (value as ITypeOfOperation)?.TypeOperand;
            if (type is null)
            {
                DynamicResolutions.Add(invocation.GetLocation());
                return;
            }
        }
        if (type is null) return;
        if (type is ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Method, DeclaringMethod: { } declaring } parameter)
        {
            Resolvers.Add((declaring.OriginalDefinition, parameter.Ordinal));
            return;
        }
        if (type is ITypeParameterSymbol || type.TypeKind == TypeKind.Error) return;
        string methodName = name.Identifier.ValueText;
        string kind = methodName.StartsWith("GetRequired", StringComparison.Ordinal) ? DiRegistrationUseKinds.GetRequiredService
            : methodName.EndsWith("Services", StringComparison.Ordinal) ? DiRegistrationUseKinds.GetServices : DiRegistrationUseKinds.GetService;
        var key = operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "serviceKey") is { } keyArgument ? DiRegistrationReader.ReadKey(keyArgument.Value) : null;
        Uses.Add(new(type, kind, DiRegistrationReader.Snippet(invocation), invocation.GetLocation(), key));
    }

    private void ReadGeneric(InvocationExpressionSyntax invocation)
    {
        if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method) return;
        GenericCalls.Add((method.ReducedFrom is null ? method : method.GetConstructedReducedFrom() ?? method, invocation.GetLocation(), DiRegistrationReader.Snippet(invocation)));
    }

    private static SimpleNameSyntax? NameOf(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name,
        MemberBindingExpressionSyntax binding => binding.Name,
        SimpleNameSyntax simple => simple,
        _ => null,
    };

    private bool Mentions(TypeSyntax type) => type.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().Any(name => names.Contains(name.Identifier.ValueText));

    private bool InRegistration(TextSpan span) => registrationSpans.Any(registration => registration.Contains(span));

    private static bool InResolveCall(SyntaxNode node) =>
        node.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } } && NameOf(invocation) is { } name && ResolveMethods.Contains(name.Identifier.ValueText);
}
