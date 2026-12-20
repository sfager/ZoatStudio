using System.Diagnostics;
using System.Xml;
using System.Xml.Xsl;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Xml;

namespace ZoatStudio.Engines;

/// <summary>
/// XSLT 1.0 through the built-in <see cref="XslCompiledTransform"/>. The document() function and script blocks stay off
/// (<see cref="XsltSettings.Default"/>) and no XmlResolver is supplied, so a stylesheet cannot read files or run code.
/// </summary>
public sealed class XslCompiledTransformEngine : IXsltEngine
{
    public string Name => "xslcompiledtransform";

    public IReadOnlySet<XsltVersion> SupportedVersions { get; } = new HashSet<XsltVersion> { XsltVersion.V1_0 };

    public Task<CompileResult> CompileAsync(string xslt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var transform = new XslCompiledTransform();
            using var reader = SecureXml.CreateReader(xslt);
            transform.Load(reader, XsltSettings.Default, null);
            return Task.FromResult(new CompileResult(true, new Compiled(transform), []));
        }
        catch (XsltException ex)
        {
            return Task.FromResult(Failed(ex.Message, ex.LineNumber, ex.LinePosition));
        }
        catch (XmlException ex)
        {
            return Task.FromResult(Failed(ex.Message, ex.LineNumber, ex.LinePosition));
        }
    }

    public async Task<TransformResult> TransformAsync(
        ICompiledStylesheet stylesheet, Stream input, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        var transform = ((Compiled)stylesheet).Transform;
        var stopwatch = Stopwatch.StartNew();
        var messages = new List<string>();

        try
        {
            var work = Task.Run(() => Run(transform, input, parameters, messages, cancellationToken), cancellationToken);
            // WaitAsync lets a caller walk away from a stylesheet that never returns; the output stream also checks the token.
            var output = await work.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new TransformResult(true, output, messages, stopwatch.Elapsed, []);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (XsltException ex)
        {
            return Fault(ex.Message, ex.LineNumber, ex.LinePosition, EngineDiagnosticCodes.RuntimeError, messages, stopwatch);
        }
        catch (XmlException ex)
        {
            return Fault(ex.Message, ex.LineNumber, ex.LinePosition, EngineDiagnosticCodes.InputNotReadable, messages, stopwatch);
        }
    }

    private static string Run(XslCompiledTransform transform, Stream input, IReadOnlyDictionary<string, string> parameters,
        List<string> messages, CancellationToken cancellationToken)
    {
        var arguments = new XsltArgumentList();
        foreach (var (name, value) in parameters)
        {
            arguments.AddParam(name, "", value);
        }
        arguments.XsltMessageEncountered += (_, e) => messages.Add(e.Message);

        var settings = transform.OutputSettings?.Clone() ?? new XmlWriterSettings { Indent = true };
        using var buffer = new MemoryStream();
        using (var checkedStream = new CancellableStream(buffer, cancellationToken))
        using (var writer = XmlWriter.Create(checkedStream, settings))
        using (var reader = SecureXml.CreateReader(input))
        {
            transform.Transform(reader, arguments, writer);
        }
        // The writer puts the encoding's byte-order mark first; it is not part of the text.
        var bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        var preamble = settings.Encoding.GetPreamble();
        return settings.Encoding.GetString(bytes.StartsWith(preamble) ? bytes[preamble.Length..] : bytes);
    }

    private static CompileResult Failed(string message, int line, int column) =>
        new(false, null, [new Diagnostic(Severity.Error, EngineDiagnosticCodes.CompileError, message,
            new DiagnosticLocation(Line: line > 0 ? line : null, Column: column > 0 ? column : null))]);

    private static TransformResult Fault(string message, int line, int column, string code, List<string> messages, Stopwatch stopwatch) =>
        new(false, null, messages, stopwatch.Elapsed, [new Diagnostic(Severity.Error, code, message,
            new DiagnosticLocation(Line: line > 0 ? line : null, Column: column > 0 ? column : null))]);

    private sealed class Compiled(XslCompiledTransform transform) : ICompiledStylesheet
    {
        public XslCompiledTransform Transform { get; } = transform;
    }

    /// <summary>Checks the token on every write, so a stylesheet producing endless output stops when asked.</summary>
    private sealed class CancellableStream(Stream inner, CancellationToken token) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            token.ThrowIfCancellationRequested();
            inner.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            token.ThrowIfCancellationRequested();
            inner.Write(buffer);
        }
    }
}
