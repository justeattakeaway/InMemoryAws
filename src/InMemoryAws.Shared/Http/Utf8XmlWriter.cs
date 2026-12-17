using System.Buffers;
using System.Text;

namespace InMemoryAws.Http;

/// <summary>
/// Allocation-free UTF-8 XML writer over an <see cref="IBufferWriter{T}"/>, replacing
/// <see cref="System.Xml.XmlWriter"/> for AWS Query protocol responses (SNS and SQS Query).
/// </summary>
internal ref struct Utf8XmlWriter
{
    private static ReadOnlySpan<byte> XmlDeclaration => "<?xml version=\"1.0\" encoding=\"utf-8\"?>"u8;
    private static ReadOnlySpan<byte> AmpEscape => "&amp;"u8;
    private static ReadOnlySpan<byte> LtEscape => "&lt;"u8;
    private static ReadOnlySpan<byte> GtEscape => "&gt;"u8;
    private static ReadOnlySpan<byte> CrEscape => "&#xD;"u8;

    private readonly IBufferWriter<byte> _output;
    private readonly bool _entitizeNewLines;

    public Utf8XmlWriter(IBufferWriter<byte> output, bool entitizeNewLines = false)
    {
        _output = output;
        _entitizeNewLines = entitizeNewLines;
    }

    public void WriteXmlDeclaration() => WriteRaw(XmlDeclaration);

    public void WriteStartElement(string localName)
    {
        var span = _output.GetSpan(localName.Length + 2);
        span[0] = (byte)'<';
        WriteAscii(localName, span.Slice(1));
        span[localName.Length + 1] = (byte)'>';
        _output.Advance(localName.Length + 2);
    }

    public void WriteStartElement(string localName, string xmlNamespace)
    {
        // <localName xmlns="xmlNamespace">
        var length = localName.Length + xmlNamespace.Length + 10;
        var span = _output.GetSpan(length);
        var pos = 0;
        span[pos++] = (byte)'<';
        WriteAscii(localName, span.Slice(pos));
        pos += localName.Length;
        " xmlns=\""u8.CopyTo(span.Slice(pos));
        pos += 8;
        WriteAscii(xmlNamespace, span.Slice(pos));
        pos += xmlNamespace.Length;
        span[pos++] = (byte)'"';
        span[pos++] = (byte)'>';
        _output.Advance(pos);
    }

    public void WriteEndElement(string localName)
    {
        var span = _output.GetSpan(localName.Length + 3);
        span[0] = (byte)'<';
        span[1] = (byte)'/';
        WriteAscii(localName, span.Slice(2));
        span[localName.Length + 2] = (byte)'>';
        _output.Advance(localName.Length + 3);
    }

    public void WriteEmptyElement(string localName)
    {
        var span = _output.GetSpan(localName.Length + 4);
        span[0] = (byte)'<';
        WriteAscii(localName, span.Slice(1));
        span[localName.Length + 1] = (byte)' ';
        span[localName.Length + 2] = (byte)'/';
        span[localName.Length + 3] = (byte)'>';
        _output.Advance(localName.Length + 4);
    }

    public void WriteElementString(string localName, string? value)
    {
        WriteStartElement(localName);
        if (!string.IsNullOrEmpty(value))
        {
            WriteEscapedText(value!.AsSpan());
        }

        WriteEndElement(localName);
    }

    private void WriteEscapedText(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty)
        {
            var special = IndexOfSpecialChar(text);
            if (special < 0)
            {
                WriteUtf8(text);
                return;
            }

            if (special > 0)
            {
                WriteUtf8(text.Slice(0, special));
            }

            var c = text[special];
            switch (c)
            {
                case '&':
                    WriteRaw(AmpEscape);
                    text = text.Slice(special + 1);
                    break;
                case '<':
                    WriteRaw(LtEscape);
                    text = text.Slice(special + 1);
                    break;
                case '>':
                    WriteRaw(GtEscape);
                    text = text.Slice(special + 1);
                    break;
                case '\r':
                    if (_entitizeNewLines)
                    {
                        WriteRaw(CrEscape);
                        text = text.Slice(special + 1);
                    }
                    else
                    {
                        WriteByte((byte)'\n');
                        text = special + 1 < text.Length && text[special + 1] == '\n'
                            ? text.Slice(special + 2)
                            : text.Slice(special + 1);
                    }

                    break;
            }
        }
    }

    private static int IndexOfSpecialChar(ReadOnlySpan<char> text)
    {
#if NET8_0_OR_GREATER
        return text.IndexOfAny(SpecialChars);
#else
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '&' or '<' or '>' or '\r')
            {
                return i;
            }
        }

        return -1;
#endif
    }

#if NET8_0_OR_GREATER
    private static readonly SearchValues<char> SpecialChars = SearchValues.Create("&<>\r");
#endif

    private void WriteUtf8(ReadOnlySpan<char> text)
    {
        var byteCount = text.Length <= 256
            ? Encoding.UTF8.GetMaxByteCount(text.Length)
            : Encoding.UTF8.GetByteCount(text);
        var span = _output.GetSpan(byteCount);
        var written = Encoding.UTF8.GetBytes(text, span);
        _output.Advance(written);
    }

    private void WriteRaw(ReadOnlySpan<byte> bytes)
    {
        var span = _output.GetSpan(bytes.Length);
        bytes.CopyTo(span);
        _output.Advance(bytes.Length);
    }

    private void WriteByte(byte value)
    {
        var span = _output.GetSpan(1);
        span[0] = value;
        _output.Advance(1);
    }

    private static void WriteAscii(string ascii, Span<byte> destination)
    {
        for (var i = 0; i < ascii.Length; i++)
        {
            destination[i] = (byte)ascii[i];
        }
    }
}
