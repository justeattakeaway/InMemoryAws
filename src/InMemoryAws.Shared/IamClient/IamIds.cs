using System.Security.Cryptography;

namespace InMemoryAws.Iam;

/// <summary>The unique ids, access keys and secrets IAM and STS mint.</summary>
internal static class IamIds
{
    /// <summary>An access key that lasts until it is deleted.</summary>
    public const string LongTermKeyPrefix = "AKIA";

    /// <summary>An access key of temporary credentials.</summary>
    public const string SessionKeyPrefix = "ASIA";

    private const string UserPrefix = "AIDA";
    private const string RolePrefix = "AROA";
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    private static readonly RandomNumberGenerator Random = RandomNumberGenerator.Create();

    public static string NewUserId() => NewId(UserPrefix);

    public static string NewRoleId() => NewId(RolePrefix);

    public static string NewGroupId() => NewId("AGPA");

    public static string NewPolicyId() => NewId("ANPA");

    public static string NewInstanceProfileId() => NewId("AIPA");

    /// <summary>Whether a trust policy's principal is a user's or role's unique id, as one is left there when it is deleted.</summary>
    public static bool IsPrincipalId(string value) =>
        value.Length is >= 16 and <= 128
        && (value.StartsWith(UserPrefix, StringComparison.Ordinal) || value.StartsWith(RolePrefix, StringComparison.Ordinal))
        && value.All(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9'));

    /// <summary>
    /// An access key id carrying the account it belongs to, laid out as AWS lays its own out: the account
    /// number is the first forty bits, less one, of the ten bytes the key's base32 text holds.
    /// </summary>
    public static string NewAccessKeyId(string prefix, string accountId)
    {
        var bytes = Bytes(10);
        var account = long.Parse(accountId, NumberStyles.None, CultureInfo.InvariantCulture);
        var head = (account << 7) | (uint)(bytes[5] & 0x7F) | ((long)(bytes[0] & 0x80) << 40);
        for (var i = 5; i >= 0; i--)
        {
            bytes[i] = (byte)head;
            head >>= 8;
        }

        var text = new StringBuilder(prefix, 20);
        for (var i = 0; i < 16; i++)
        {
            var bit = i * 5;
            var window = (bytes[bit / 8] << 8) | (bit / 8 + 1 < bytes.Length ? bytes[(bit / 8) + 1] : 0);
            text.Append(Alphabet[(window >> (11 - (bit % 8))) & 0x1F]);
        }

        return text.ToString();
    }

    /// <summary>The account an access key id carries; null for text that isn't one of these keys.</summary>
    public static string? AccountOf(string accessKeyId)
    {
        if (accessKeyId.Length != 20
            || !(accessKeyId.StartsWith(LongTermKeyPrefix, StringComparison.Ordinal) || accessKeyId.StartsWith(SessionKeyPrefix, StringComparison.Ordinal)))
        {
            return null;
        }

        // Ten base32 digits are fifty bits, of which the top forty-eight are the bytes the account is in.
        long value = 0;
        for (var i = 4; i < 14; i++)
        {
            var digit = Alphabet.IndexOf(accessKeyId[i], StringComparison.Ordinal);
            if (digit < 0)
            {
                return null;
            }

            value = (value << 5) | (uint)digit;
        }

        var account = ((value >> 2) & 0x7FFFFFFFFF80) >> 7;
        return account <= 999_999_999_999 ? account.ToString("D12", CultureInfo.InvariantCulture) : null;
    }

    /// <summary>A forty-character secret access key.</summary>
    public static string NewSecret() => Convert.ToBase64String(Bytes(30));

    /// <summary>
    /// The token temporary credentials are used with, <paramref name="length"/> characters long. It
    /// holds nothing: the cloud keeps the session.
    /// </summary>
    public static string NewSessionToken(int length)
    {
        const string prefix = "IQoJb3JpZ2luX2Vj";
        return (prefix + Convert.ToBase64String(Bytes(length))).Substring(0, length);
    }

    /// <summary>The id an access-denied message gives for its details.</summary>
    public static string NewAuthorizationId() => RandomText(25).ToLowerInvariantText();

    private static string NewId(string prefix) => prefix + RandomText(17);

    private static string RandomText(int length)
    {
        var text = new StringBuilder(length);
        foreach (var value in Bytes(length))
        {
            text.Append(Alphabet[value & 0x1F]);
        }

        return text.ToString();
    }

    private static byte[] Bytes(int length)
    {
        var bytes = new byte[length];
        Random.GetBytes(bytes);
        return bytes;
    }

#pragma warning disable CA1308 // The id is written in lower case.
    private static string ToLowerInvariantText(this string text) => text.ToLowerInvariant();
#pragma warning restore CA1308
}
