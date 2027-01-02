using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.Extensibility.Hosting;
using WpfStudio.Extensions.Host.Contexts;
using WpfStudio.Extensions.Host.NewModel.Commands;
using WpfStudio.Extensions.Host.NewModel.Conditions;
using WpfStudio.Extensions.Host.NewModel.Documents;
using WpfStudio.Extensions.Host.NewModel.Editors;
using WpfStudio.Extensions.Host.NewModel.Windows;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// Registers what runs extensions of the newer model.
/// </summary>
internal static class NewModelEx
{
    /// <summary>
    /// Adds the services.
    /// </summary>
    /// <param name="services">The services.</param>
    public static void AddNewModel(this IServiceCollection services)
    {
        services.AddSingleton<ContextValues>();
        services.AddSingleton<ClientContexts>();
        services.AddSingleton<ModelConditions>();
        services.AddSingleton<ToolWindowTable>();
        services.AddSingleton<DocumentKinds>();
        services.AddSingleton<ModelEditors>();
        services.AddSingleton<IShellServices, ShellFeatures>();
        services.AddSingleton<IOutputServices, OutputFeatures>();
        services.AddSingleton<IDocumentServices, DocumentFeatures>();
        services.AddSingleton<IEditorServices, EditorFeatures>();
        services.AddSingleton<IModelServices, ModelServices>();
        services.AddSingleton<ModelParts>();
        services.AddSingleton<IExtensionListener, ModelHost>();
    }
}
