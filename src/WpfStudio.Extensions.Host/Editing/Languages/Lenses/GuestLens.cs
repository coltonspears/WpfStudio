using Microsoft.VisualStudio.Language.CodeLens;
using Microsoft.VisualStudio.Language.CodeLens.Remoting;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensibility.Languages.Lenses;

namespace WpfStudio.Extensions.Host.Editing.Languages.Lenses;

/// <summary>
/// What one extension says about one declaration.
/// </summary>
/// <param name="provider">The extension.</param>
/// <param name="path">The file.</param>
/// <param name="project">The project of the file.</param>
/// <param name="guard">Keeps its failures with it.</param>
/// <param name="onChanged">Called when it would say something else.</param>
internal sealed class GuestLens(IAsyncCodeLensDataPointProvider provider, string path, Guid project, IGuardedOperations guard, Func<Task> onChanged) : IDisposable
{
    private readonly SemaphoreSlim _turn = new(1);
    private IAsyncCodeLensDataPoint? _point;
    private CodeLensDataPointDescriptor? _said;
    private string? _code;

    /// <summary>
    /// Finds what it says.
    /// </summary>
    /// <param name="element">The declaration.</param>
    /// <param name="code">The text of it.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>Null when it says nothing.</returns>
    public async Task<CodeLensDataPointDescriptor?> AskAsync(CodeElement element, string code, CancellationToken cancellationToken = default)
    {
        await _turn.WaitAsync(cancellationToken);
        try
        {
            if (_code != code)
            {
                var place = PlaceOf(element);
                _point ??= await CreateAsync(element, place, cancellationToken);
                _said = _point is null ? null : await guard.CallExtensionPointAsync(provider, () => _point.GetDataAsync(place, cancellationToken), null);
                _code = code;
            }

            return _said;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// Finds what shows after a click.
    /// </summary>
    /// <param name="element">The declaration.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public Task<CodeLensDetailsDescriptor?> DescribeAsync(CodeElement element, CancellationToken cancellationToken = default) => _point is { } point
        ? guard.CallExtensionPointAsync(provider, () => point.GetDetailsAsync(PlaceOf(element), cancellationToken), null)
        : Task.FromResult<CodeLensDetailsDescriptor?>(null);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_point is { } point)
        {
            point.InvalidatedAsync -= OnInvalidatedAsync;
            guard.CallExtensionPoint(provider, () => (point as IDisposable)?.Dispose());
        }
    }

    private async Task<IAsyncCodeLensDataPoint?> CreateAsync(CodeElement element, CodeLensDescriptorContext place, CancellationToken cancellationToken = default)
    {
        var descriptor = new CodeLensDescriptor
        {
            FilePath = path,
            ProjectGuid = project,
            ElementDescription = element.Description,
            ApplicableToSpan = place.ApplicableSpan,
            Kind = KindOf(element.Kind)
        };
        if (!await guard.CallExtensionPointAsync(provider, () => provider.CanCreateDataPointAsync(descriptor, place, cancellationToken), false))
        {
            return null;
        }

        var point = await guard.CallExtensionPointAsync(provider, () => provider.CreateDataPointAsync(descriptor, place, cancellationToken), null);
        if (point is not null)
        {
            point.InvalidatedAsync += OnInvalidatedAsync;
        }

        return point;
    }

    private Task OnInvalidatedAsync(object? sender, EventArgs e)
    {
        _code = null;

        return onChanged();
    }

    private static CodeLensDescriptorContext PlaceOf(CodeElement element) => new(new Span(element.Start, element.Length), new Dictionary<object, object>());

    private static CodeElementKinds KindOf(CodeElementKind kind) => kind switch
    {
        CodeElementKind.Class       => CodeElementKinds.Class,
        CodeElementKind.Interface   => CodeElementKinds.Interface,
        CodeElementKind.Struct      => CodeElementKinds.Struct,
        CodeElementKind.Enum        => CodeElementKinds.Enum,
        CodeElementKind.Method      => CodeElementKinds.Method,
        CodeElementKind.Constructor => CodeElementKinds.Constructor,
        CodeElementKind.Property    => CodeElementKinds.Property,
        CodeElementKind.Event       => CodeElementKinds.Event,
        CodeElementKind.Field       => CodeElementKinds.Field,
        _                           => CodeElementKinds.Unspecified
    };
}
