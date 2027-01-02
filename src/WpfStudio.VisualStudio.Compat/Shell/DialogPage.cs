using System.Collections;
using System.ComponentModel;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A page of an extension's settings.
/// </summary>
public class DialogPage : Component, System.Windows.Forms.IWin32Window, IProfileManager
{
    private System.Windows.Forms.PropertyGrid _grid;

    public DialogPage()
    {
    }

    public DialogPage(Threading.JoinableTaskContext joinableTaskContext)
    {
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public virtual object AutomationObject => this;

    IntPtr System.Windows.Forms.IWin32Window.Handle => Window?.Handle ?? IntPtr.Zero;

    protected virtual System.Windows.Forms.IWin32Window Window => _grid ??= new System.Windows.Forms.PropertyGrid { SelectedObject = AutomationObject, ToolbarVisible = false };

    protected string SettingsRegistryPath { get; set; }

    protected virtual string SharedSettingsStorePath => @"ApplicationPrivateSettings\" + AutomationObject.GetType().FullName.Replace('.', '\\');

    internal System.Windows.Forms.IWin32Window WindowCore => Window;

    private string CollectionPath => SettingsRegistryPath ?? SharedSettingsStorePath;

    public virtual void LoadSettingsFromStorage()
    {
        var store = SettingsManager.Current.GetReadOnlySettingsStore(SettingsScope.UserSettings);
        if (!store.CollectionExists(CollectionPath))
        {
            return;
        }

        foreach (PropertyDescriptor property in Stored())
        {
            if (!store.PropertyExists(CollectionPath, property.Name))
            {
                continue;
            }

            try
            {
                property.SetValue(AutomationObject, property.Converter.ConvertFromInvariantString(store.GetString(CollectionPath, property.Name)));
            }
            catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException)
            {
                // A value that a newer or older version of the extension wrote. The property keeps its default.
            }
        }
    }

    public virtual void SaveSettingsToStorage()
    {
        var store = SettingsManager.Current.GetWritableSettingsStore(SettingsScope.UserSettings);
        store.CreateCollection(CollectionPath);
        foreach (PropertyDescriptor property in Stored())
        {
            store.SetString(CollectionPath, property.Name, property.Converter.ConvertToInvariantString(property.GetValue(AutomationObject)) ?? string.Empty);
        }
    }

    public virtual void ResetSettings()
    {
        foreach (PropertyDescriptor property in Stored())
        {
            if (property.CanResetValue(AutomationObject))
            {
                property.ResetValue(AutomationObject);
            }
        }
    }

    internal void Activate()
    {
        OnActivate(new CancelEventArgs());
    }

    internal bool Apply()
    {
        var args = new PageApplyEventArgs();
        OnApply(args);
        return args.ApplyBehavior == ApplyKind.Apply;
    }

    internal void CloseCore()
    {
        OnClosed(EventArgs.Empty);
    }

    protected virtual void OnActivate(CancelEventArgs e)
    {
    }

    protected virtual void OnDeactivate(CancelEventArgs e)
    {
    }

    protected virtual void OnApply(PageApplyEventArgs e)
    {
        if (e.ApplyBehavior == ApplyKind.Apply)
        {
            SaveSettingsToStorage();
        }
    }

    protected virtual void OnClosed(EventArgs e)
    {
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _grid?.Dispose();
        }

        base.Dispose(disposing);
    }

    private IEnumerable Stored()
    {
        foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(AutomationObject))
        {
            var converter = property.Converter;
            if (!property.IsReadOnly
                && property.SerializationVisibility != DesignerSerializationVisibility.Hidden
                && property.ComponentType != typeof(DialogPage)
                && converter.CanConvertTo(typeof(string))
                && converter.CanConvertFrom(typeof(string)))
            {
                yield return property;
            }
        }
    }

    public enum ApplyKind
    {
        Apply = 0,
        Cancel = 1,
        CancelNoNavigate = 2
    }

    protected class PageApplyEventArgs : EventArgs
    {
        public ApplyKind ApplyBehavior { get; set; }
    }
}
