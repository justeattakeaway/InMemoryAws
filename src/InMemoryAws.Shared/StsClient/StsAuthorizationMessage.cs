namespace InMemoryAws;

/// <summary>The text of a <c>DecodeAuthorizationMessage</c> request, base64 in either alphabet.</summary>
internal static class StsAuthorizationMessage
{
    /// <summary>The bytes <paramref name="encoded"/> stands for, or its own when it isn't base64.</summary>
    public static byte[] Bytes(string encoded)
    {
        var text = encoded.Replace('-', '+').Replace('_', '/').TrimEnd('=');
        try
        {
            return Convert.FromBase64String(text + new string('=', (4 - (text.Length % 4)) % 4));
        }
        catch (FormatException)
        {
            return Encoding.UTF8.GetBytes(encoded);
        }
    }
}
