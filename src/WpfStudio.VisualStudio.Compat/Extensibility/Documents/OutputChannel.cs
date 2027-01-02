using System.IO;
using System.Text;
using Microsoft.VisualStudio.Extensibility.Helpers;
using Microsoft.VisualStudio.Extensibility.Hosting;

namespace Microsoft.VisualStudio.Extensibility.Documents;

/// <summary>
/// A page of the Output window.
/// </summary>
public sealed class OutputChannel : DisposableObject
{
    internal OutputChannel(string name, IOutputServices output)
    {
        Writer = new ChannelWriter(name, output);
    }

    public TextWriter Writer { get; }

    public Task WriteAsync(string text) => Writer.WriteAsync(text);

    public Task WriteLineAsync(string text) => Writer.WriteLineAsync(text);

    private sealed class ChannelWriter(string name, IOutputServices output) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value) => output.Write(name, value.ToString());

        public override void Write(string value) => output.Write(name, value ?? "");

        public override void WriteLine(string value) => output.Write(name, value + Environment.NewLine);

        public override Task WriteAsync(string value)
        {
            Write(value);

            return Task.CompletedTask;
        }

        public override Task WriteLineAsync(string value)
        {
            WriteLine(value);

            return Task.CompletedTask;
        }
    }
}
