using System.Text;
using System.Text.RegularExpressions;

namespace InMemoryAws.S3;

/// <summary>
/// User metadata values as S3 returns them. S3 decodes RFC 2047 encoded words in a value before it
/// stores it, and encodes a value that is not US-ASCII as one mail-safe encoded word when it returns
/// it, so every spelling of a text (Q or B encoding, one word or several) reads back as one value:
/// <c>=?UTF-8?B?...?=</c> over the text's UTF-8 bytes.
/// </summary>
internal static class S3MetadataValues
{
    private static readonly Regex EncodedWord = new(@"=\?([^?]+)\?([BbQq])\?([^?]*)\?=", RegexOptions.CultureInvariant);

    // RFC 2047 section 6.2: white space between two adjacent encoded words is not part of the text.
    private static readonly Regex SpaceBetweenWords = new(@"\?=\s+=\?", RegexOptions.CultureInvariant);

    /// <summary>
    /// The value S3 answers for a stored <paramref name="value"/>: one B encoded word when its encoded
    /// words stand for text that is not US-ASCII, else the value as sent.
    /// </summary>
    public static string MailSafe(string value)
    {
        if (value.IndexOf("=?", StringComparison.Ordinal) < 0)
        {
            return value;
        }

        var undecodable = false;
        var text = EncodedWord.Replace(SpaceBetweenWords.Replace(value, "?==?"), word =>
        {
            if (TryDecode(word, out var decoded))
            {
                return decoded;
            }

            undecodable = true;
            return word.Value;
        });
        if (undecodable || text.All(c => c < 128))
        {
            return value;
        }

        return "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) + "?=";
    }

    private static bool TryDecode(Match word, out string text)
    {
        text = string.Empty;
        try
        {
            var charset = Encoding.GetEncoding(word.Groups[1].Value);
            var data = word.Groups[3].Value;
            byte[] bytes;
            if (word.Groups[2].Value is "B" or "b")
            {
                bytes = Convert.FromBase64String(data);
            }
            else
            {
                var decoded = new List<byte>(data.Length);
                for (var i = 0; i < data.Length; i++)
                {
                    if (data[i] == '=')
                    {
                        if (i + 2 >= data.Length)
                        {
                            return false;
                        }

                        decoded.Add(Convert.ToByte(data.Substring(i + 1, 2), 16));
                        i += 2;
                    }
                    else
                    {
                        decoded.Add(data[i] == '_' ? (byte)' ' : (byte)data[i]);
                    }
                }

                bytes = decoded.ToArray();
            }

            text = charset.GetString(bytes);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return false;
        }
    }
}
