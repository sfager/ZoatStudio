using System.Text;
using System.Xml;

namespace ZoatStudio.Generator;

/// <summary>An indenting XmlWriter over a byte buffer that can say which line it is on. Always LF, UTF-8 without a BOM.</summary>
internal sealed class LineTrackingWriter : IDisposable
{
    private readonly MemoryStream _stream = new();
    private int _lines;
    private long _scanned;

    public LineTrackingWriter()
    {
        Writer = XmlWriter.Create(_stream, new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
            Encoding = new UTF8Encoding(false),
            OmitXmlDeclaration = false,
        });
    }

    public XmlWriter Writer { get; }

    /// <summary>The 1-based line holding the token written last.</summary>
    public int CurrentLine()
    {
        Writer.Flush();
        var buffer = _stream.GetBuffer();
        for (; _scanned < _stream.Length; _scanned++)
        {
            if (buffer[_scanned] == (byte)'\n')
            {
                _lines++;
            }
        }
        return _lines + 1;
    }

    public string Finish()
    {
        Writer.Flush();
        return new UTF8Encoding(false).GetString(_stream.GetBuffer(), 0, (int)_stream.Length);
    }

    public void Dispose()
    {
        Writer.Dispose();
        _stream.Dispose();
    }
}
