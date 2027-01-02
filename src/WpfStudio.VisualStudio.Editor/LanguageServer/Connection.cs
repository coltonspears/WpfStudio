using System;
using System.IO;

namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// How to talk to a server.
    /// </summary>
    public class Connection : IDisposable
    {
        public Connection(Stream reader, Stream writer)
        {
            Reader = reader ?? throw new ArgumentNullException(nameof(reader));
            Writer = writer ?? throw new ArgumentNullException(nameof(writer));
        }

        public Stream Reader { get; }

        public Stream Writer { get; }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                Reader.Dispose();
                Writer.Dispose();
            }
        }
    }
}
