using System.Net;

namespace InMemoryAws;

/// <summary>
/// A value a policy states, matched as IAM matches it: <c>*</c> stands for any run of characters and
/// <c>?</c> for any one, except where a policy variable put them there, as those are literal.
/// </summary>
/// <param name="Text">The value, its policy variables already replaced.</param>
/// <param name="Literal">
/// Which characters of <paramref name="Text"/> stand for themselves even if they are wildcards;
/// <see langword="null"/> when none do.
/// </param>
internal readonly record struct PolicyPattern(string Text, bool[]? Literal = null)
{
    private static readonly char[] Wildcards = ['*', '?'];

    /// <summary>Whether the pattern matches the whole of <paramref name="value"/>.</summary>
    public bool Matches(string value, bool ignoreCase = false) => Matches(0, Text.Length, value, 0, value.Length, ignoreCase);

    /// <summary>
    /// Whether the pattern matches an ARN component by component, as the <c>Arn</c> operators do: a
    /// wildcard in one of the first five components never reaches past its colon.
    /// </summary>
    public bool MatchesArn(string value)
    {
        int p = 0, v = 0;
        for (var component = 0; component < 5; component++)
        {
            var patternEnd = Text.IndexOf(':', p);
            if (patternEnd < 0)
            {
                break;
            }

            var valueEnd = value.IndexOf(':', v);
            if (valueEnd < 0 || !Matches(p, patternEnd, value, v, valueEnd, ignoreCase: false))
            {
                return false;
            }

            p = patternEnd + 1;
            v = valueEnd + 1;
        }

        return Matches(p, Text.Length, value, v, value.Length, ignoreCase: false);
    }

    /// <summary>Whether <paramref name="address"/> is within <paramref name="cidr"/>; <see langword="null"/> when either is malformed.</summary>
    public static bool? InCidr(string cidr, string address)
    {
        var slash = cidr.IndexOf('/', StringComparison.Ordinal);
        if (!IPAddress.TryParse(slash < 0 ? cidr : cidr[..slash], out var network)
            || !IPAddress.TryParse(address, out var ip))
        {
            return null;
        }

        network = Canonical(network);
        ip = Canonical(ip);
        var networkBytes = network.GetAddressBytes();
        var ipBytes = ip.GetAddressBytes();
        var maxBits = networkBytes.Length * 8;
        var bits = maxBits;
        if (slash >= 0
            && (!int.TryParse(cidr[(slash + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out bits)
                || bits > maxBits))
        {
            return null;
        }

        if (networkBytes.Length != ipBytes.Length)
        {
            return false;
        }

        for (var i = 0; i < networkBytes.Length && bits > 0; i++, bits -= 8)
        {
            var mask = bits >= 8 ? 0xFF : (byte)(0xFF << (8 - bits));
            if ((networkBytes[i] & mask) != (ipBytes[i] & mask))
            {
                return false;
            }
        }

        return true;

        static IPAddress Canonical(IPAddress value) => value.IsIPv4MappedToIPv6 ? value.MapToIPv4() : value;
    }

    private bool Matches(int start, int end, string value, int valueStart, int valueEnd, bool ignoreCase)
    {
        if (Text.IndexOfAny(Wildcards, start, end - start) < 0)
        {
            return end - start == valueEnd - valueStart
                && string.Compare(Text, start, value, valueStart, end - start, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) == 0;
        }

        int p = start, v = valueStart, star = -1, resume = 0;
        while (v < valueEnd)
        {
            if (p < end && IsWildcard(p, '*'))
            {
                star = p++;
                resume = v;
            }
            else if (p < end && (IsWildcard(p, '?') || CharEquals(Text[p], value[v], ignoreCase)))
            {
                p++;
                v++;
            }
            else if (star >= 0)
            {
                p = star + 1;
                v = ++resume;
            }
            else
            {
                return false;
            }
        }

        while (p < end && IsWildcard(p, '*'))
        {
            p++;
        }

        return p == end;
    }

    private bool IsWildcard(int index, char wildcard) =>
        Text[index] == wildcard && (Literal is null || !Literal[index]);

    private static bool CharEquals(char a, char b, bool ignoreCase) =>
        a == b || (ignoreCase && char.ToUpperInvariant(a) == char.ToUpperInvariant(b));
}
