namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Writes what a package provides into the IDE's registration. WpfStudio reads that from the files of the extension.
/// </summary>
public abstract class RegistrationAttribute : Attribute
{
    public override object TypeId => this;

    public abstract void Register(RegistrationContext context);

    public abstract void Unregister(RegistrationContext context);

    protected static string GetPackageRegKeyPath(Guid packageId)
    {
        return $@"Packages\{packageId:B}";
    }

    public abstract class Key : IDisposable
    {
        public abstract void Close();

        public abstract Key CreateSubkey(string name);

        public abstract void SetValue(string valueName, object value);

        void IDisposable.Dispose()
        {
            Close();
            GC.SuppressFinalize(this);
        }
    }

    public abstract class RegistrationContext
    {
        public abstract string CodeBase { get; }

        public abstract string ComponentPath { get; }

        public abstract Type ComponentType { get; }

        public abstract string InprocServerPath { get; }

        public abstract System.IO.TextWriter Log { get; }

        public abstract RegistrationMethod RegistrationMethod { get; }

        public abstract string RootFolder { get; }

        public abstract Key CreateKey(string name);

        public abstract string EscapePath(string str);

        public abstract void RemoveKey(string name);

        public abstract void RemoveKeyIfEmpty(string name);

        public abstract void RemoveValue(string keyname, string valuename);
    }
}
