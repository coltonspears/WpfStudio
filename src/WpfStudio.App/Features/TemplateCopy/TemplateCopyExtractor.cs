using System.IO.Packaging;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xaml.Schema;
using System.Xml;
using WpfStudio.Core.Xaml.TemplateCopy;
using XamlException = System.Xaml.XamlException;
using XamlReader = System.Windows.Markup.XamlReader;
using XamlWriter = System.Windows.Markup.XamlWriter;

namespace WpfStudio.App.Features.TemplateCopy;

/// <summary>The serialised template or style, or why there is none.</summary>
public sealed record TemplateCopyExtraction(string? Xaml, string? Error);

/// <summary>
/// Reads WPF's own templates. The IDE is a WPF process, so the theme dictionaries that ship with every WPF runtime can be loaded
/// here; user assemblies never are. The theme's style is read straight from its dictionary instead of from a live control, because
/// a control created in this process would pick up the IDE's own implicit styles from its application resources.
/// </summary>
public static class TemplateCopyExtractor
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Type?> Types = new(StringComparer.Ordinal);

    /// <summary>How long a copy may take before the command gives up. Settable for tests on slow machines.</summary>
    public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
    /// <summary>Told which thread each copy is read on, so a test can see it is a thread of its own.</summary>
    internal static Action<Thread>? ThreadStarted { get; set; }

    /// <summary>The framework control type an element names, or null when it is not one of WPF's controls.</summary>
    public static Type? ControlType(TemplateCopyElement element)
    {
        if (!element.IsFrameworkType) return null;
        return Types.GetOrAdd(element.LocalName, static name =>
        {
            try
            {
                var type = XamlReader.GetWpfSchemaContext().GetXamlType(new XamlTypeName(TemplateCopyTarget.Presentation, name))?.UnderlyingType;
                return type is { IsPublic: true, IsAbstract: false } && typeof(Control).IsAssignableFrom(type) ? type : null;
            }
            catch (Exception exception) when (exception is XamlException or ArgumentException or TypeLoadException)
            {
                return null;
            }
        });
    }

    /// <summary>Why the element at the caret cannot be copied, in words for the status bar.</summary>
    public static string WhyNot(TemplateCopyElement element) => element.IsFrameworkType
        ? $"<{element.QualifiedName}> has no template to copy. Only controls, such as Button or ComboBox, have one."
        : $"<{element.QualifiedName}> comes from your project or a package. Only WPF's own controls can be copied: the IDE does not load your assemblies into its own process.";

    /// <summary>
    /// Serialises the <paramref name="theme"/> template or style of <paramref name="controlType"/> on a short-lived STA thread of its
    /// own, never the UI thread. Every failure comes back as <see cref="TemplateCopyExtraction.Error"/>; the thread ends either way.
    /// </summary>
    public static async Task<TemplateCopyExtraction> ExtractAsync(Type controlType, TemplateCopyTheme theme, TemplateCopyKind kind, CancellationToken token = default)
    {
        string what = kind == TemplateCopyKind.Style ? "style" : "template";
        var completion = new TaskCompletionSource<TemplateCopyExtraction>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                ThreadStarted?.Invoke(Thread.CurrentThread);
                completion.TrySetResult(Extract(controlType, theme, kind));
            }
            catch (Exception exception)
            {
                completion.TrySetResult(new(null, $"The {theme.Name} {what} of {controlType.Name} could not be read: {exception.Message}"));
            }
            // Reading the dictionary created this thread's dispatcher; shut it down so nothing it holds outlives the thread.
            // An exception escaping this thread would end the IDE, so a failed shutdown is dropped: the thread ends anyway.
            finally
            {
                try
                {
                    Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
                }
                catch (Exception) { }
            }
        }) { IsBackground = true, Name = "Template copy" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            return await completion.Task.WaitAsync(Timeout, token).ConfigureAwait(true);
        }
        catch (TimeoutException)
        {
            return new(null, $"Reading the {what} took longer than {Timeout.TotalSeconds:0} seconds. Try again.");
        }
    }

    private static TemplateCopyExtraction Extract(Type controlType, TemplateCopyTheme theme, TemplateCopyKind kind)
    {
        // Touching PackUriHelper registers the pack:// scheme, which a process without an Application has not done yet.
        _ = PackUriHelper.UriSchemePack;
        // Reading Application.Current runs Application's type initialiser, which is what makes "pack://application:,,,/" addresses
        // resolvable. The IDE has done that long before; a process that never touched Application (a test host) has not.
        _ = Application.Current;
        var dictionary = new ResourceDictionary { Source = new Uri(theme.Source, UriKind.Absolute) };
        if (dictionary[controlType] is not Style style) return new(null, $"The {theme.Name} theme has no style for {controlType.Name}.");
        object copied = style;
        if (kind == TemplateCopyKind.Template)
        {
            if (Template(style) is not { } template) return new(null, $"The {theme.Name} style of {controlType.Name} sets no template. Copy the style instead.");
            copied = template;
        }
        var builder = new StringBuilder();
        using (var writer = XmlWriter.Create(builder, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true }))
        {
            // Expression mode writes bindings and resource references as markup extensions instead of their current values.
            XamlWriter.Save(copied, new XamlDesignerSerializationManager(writer) { XamlWriterMode = XamlWriterMode.Expression });
        }
        return new(builder.ToString(), null);
    }

    /// <summary>The template the style sets outside its triggers, looking through BasedOn.</summary>
    private static ControlTemplate? Template(Style? style)
    {
        for (; style is not null; style = style.BasedOn)
            if (style.Setters.OfType<Setter>().FirstOrDefault(setter => setter.Property == Control.TemplateProperty)?.Value is ControlTemplate template) return template;
        return null;
    }
}
