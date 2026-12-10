using System.Text;

namespace MauiDesigner.Core.Files;

/// <summary>The line endings of a text file.</summary>
public enum LineEnding
{
    /// <summary>The file has a single line.</summary>
    None,

    Lf,

    CrLf,

    /// <summary>Both <c>\n</c> and <c>\r\n</c> (or a bare <c>\r</c>) occur.</summary>
    Mixed
}

/// <summary>
/// How a text file is stored: its encoding, whether it starts with a byte order mark, and its
/// line endings. A file read with <see cref="Decode"/> and written back with <see cref="Encode"/>
/// is byte for byte the same, and an edited text changes the bytes only where the text changed.
/// </summary>
public sealed record TextFileFormat(Encoding Encoding, LineEnding LineEnding)
{
    // Strict decoders: a file that is not valid in the encoding is refused rather than
    // read with replacement characters, which a save would then write back.
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly Encoding Utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    public bool HasByteOrderMark => Encoding.Preamble.Length > 0;

    /// <summary>
    /// Reads text stored as UTF-8 (with or without a byte order mark), UTF-16 or UTF-32 (with a
    /// byte order mark), or UTF-16 without one (XML text starting with <c>&lt;</c>).
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes are not valid text in any of these.</exception>
    public static (string Text, TextFileFormat Format) Decode(ReadOnlySpan<byte> bytes)
    {
        Encoding encoding = Detect(bytes);
        string text;
        try
        {
            text = encoding.GetString(bytes[encoding.Preamble.Length..]);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException(
                $"The file is not valid {encoding.WebName} text (MAUI Designer reads UTF-8 and UTF-16 files).",
                exception);
        }

        return (text, new TextFileFormat(encoding, LineEndingOf(text)));
    }

    /// <summary>The bytes of <paramref name="text"/> in this format, after <see cref="Normalize"/>.</summary>
    public byte[] Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] preamble = Encoding.GetPreamble();
        string normalized = Normalize(text);
        byte[] bytes = new byte[preamble.Length + Encoding.GetByteCount(normalized)];
        preamble.CopyTo(bytes, 0);
        Encoding.GetBytes(normalized, 0, normalized.Length, bytes, preamble.Length);
        return bytes;
    }

    /// <summary>
    /// <paramref name="text"/> with this format's line endings, when the file used one kind
    /// throughout: text editors may hand back other line endings (a Windows text box uses
    /// <c>\r</c>). A file with mixed line endings keeps whatever the text has.
    /// </summary>
    public string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return LineEnding switch
        {
            LineEnding.Lf => ReplaceLineEndings(text, "\n"),
            LineEnding.CrLf => ReplaceLineEndings(text, "\r\n"),
            _ => text
        };
    }

    public static LineEnding LineEndingOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        bool lf = false;
        bool crLf = false;
        for (int index = 0; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '\r' when index + 1 < text.Length && text[index + 1] == '\n':
                    crLf = true;
                    index++;
                    break;
                case '\r':
                    return LineEnding.Mixed;
                case '\n':
                    lf = true;
                    break;
            }
        }

        return (lf, crLf) switch
        {
            (true, true) => LineEnding.Mixed,
            (true, false) => LineEnding.Lf,
            (false, true) => LineEnding.CrLf,
            _ => LineEnding.None
        };
    }

    // string.ReplaceLineEndings also replaces form feeds and the Unicode line separators,
    // which are text, not line endings, in XAML.
    private static string ReplaceLineEndings(string text, string lineEnding)
    {
        var builder = new StringBuilder(text.Length);
        for (int index = 0; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '\r':
                    if (index + 1 < text.Length && text[index + 1] == '\n')
                    {
                        index++;
                    }

                    builder.Append(lineEnding);
                    break;
                case '\n':
                    builder.Append(lineEnding);
                    break;
                default:
                    builder.Append(text[index]);
                    break;
            }
        }

        return builder.ToString();
    }

    private static Encoding Detect(ReadOnlySpan<byte> bytes) =>
        bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => Utf8Bom,
            [0xFF, 0xFE, 0x00, 0x00, ..] => new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
            [0x00, 0x00, 0xFE, 0xFF, ..] => new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
            [0xFF, 0xFE, ..] => new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
            [0xFE, 0xFF, ..] => new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
            // XML without a byte order mark starts with '<' (XML 1.0 appendix F).
            [(byte)'<', 0x00, ..] => new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true),
            [0x00, (byte)'<', ..] => new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true),
            _ => Utf8
        };
}
