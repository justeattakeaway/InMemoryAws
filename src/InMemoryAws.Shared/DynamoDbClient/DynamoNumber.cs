using System.Numerics;

namespace InMemoryAws.DynamoDb;

/// <summary>Why a number's text does not denote a number DynamoDB can store.</summary>
internal enum DynamoNumberFault
{
    None,

    /// <summary>Not <c>[+-]?digits[.digits][eE[+-]?digits]</c>.</summary>
    NotNumeric,

    /// <summary>More than 38 significant digits.</summary>
    Precision,

    /// <summary>A magnitude of 10^126 or more.</summary>
    Overflow,

    /// <summary>A non-zero magnitude below 10^-130.</summary>
    Underflow,
}

/// <summary>
/// A DynamoDB number: up to 38 significant digits, with a magnitude from 10^-130 to below 10^126.
/// Held as <c>0.Digits × 10^Point</c> with no leading or trailing zeros in <see cref="Digits"/>, so
/// each number has one form (<c>1</c>, <c>1.0</c> and <c>10E-1</c> are the same number), which is
/// the form DynamoDB answers with.
/// </summary>
/// <remarks>
/// <see cref="decimal"/> holds only 28 or 29 digits, and <see cref="double"/> fewer, so neither
/// can hold every number DynamoDB stores.
/// </remarks>
internal readonly struct DynamoNumber : IComparable<DynamoNumber>, IEquatable<DynamoNumber>
{
    public const int MaxSignificantDigits = 38;
    private const int MinPoint = -129;
    private const int MaxPoint = 126;
    private const int MinExponent = -130;
    private const int MaxExponent = 125;

    /// <summary>The most digits of text a number may carry before its zeros are normalised away.</summary>
    private const int MaxTextDigits = MaxSignificantDigits + (MaxPoint - MinPoint);

    private DynamoNumber(bool negative, string digits, int point)
    {
        Negative = negative;
        Digits = digits;
        Point = point;
    }

    public static DynamoNumber Zero { get; } = new(false, string.Empty, 0);

    /// <summary>True for a number below zero (zero is never negative).</summary>
    public bool Negative { get; }

    /// <summary>The significant digits, empty for zero.</summary>
    public string Digits { get; } = string.Empty;

    /// <summary>Where the decimal point is: the number is <c>0.Digits × 10^Point</c>.</summary>
    public int Point { get; }

    public bool IsZero => string.IsNullOrEmpty(Digits);

    /// <summary>The number of significant digits.</summary>
    public int SignificantDigits => Digits?.Length ?? 0;

    public static bool TryParse(string? text, out DynamoNumber number) => Parse(text, out number) == DynamoNumberFault.None;

    /// <summary>Zero-allocation parsed view over a number string's integral and fractional digit spans.</summary>
    private readonly ref struct ParsedSpan
    {
        public readonly bool Negative;
        public readonly ReadOnlySpan<char> Integral;
        public readonly ReadOnlySpan<char> Fractional;
        public readonly int LeadingZeros;
        public readonly int SignificantDigits;
        public readonly int Point;
        public readonly bool AlreadyCanonical;

        public ParsedSpan(
            bool negative,
            ReadOnlySpan<char> integral,
            ReadOnlySpan<char> fractional,
            int leadingZeros,
            int significantDigits,
            int point,
            bool alreadyCanonical)
        {
            Negative = negative;
            Integral = integral;
            Fractional = fractional;
            LeadingZeros = leadingZeros;
            SignificantDigits = significantDigits;
            Point = point;
            AlreadyCanonical = alreadyCanonical;
        }

        public bool IsZero => SignificantDigits == 0;

        public char SignificantDigitAt(int index)
        {
            var pos = LeadingZeros + index;
            return pos < Integral.Length ? Integral[pos] : Fractional[pos - Integral.Length];
        }
    }

    private static DynamoNumberFault ParseSpan(string? text, out ParsedSpan parsed)
    {
        parsed = default;
        if (string.IsNullOrEmpty(text))
        {
            return DynamoNumberFault.NotNumeric;
        }

        var span = text!.AsSpan();
        var negative = false;
        var hasExplicitPlus = false;
        if (span[0] == '-')
        {
            negative = true;
            span = span[1..];
        }
        else if (span[0] == '+')
        {
            hasExplicitPlus = true;
            span = span[1..];
        }

        long exponent = 0;
        var hasExponent = false;
        var e = span.IndexOfAny('e', 'E');
        if (e >= 0)
        {
            hasExponent = true;
            var exponentText = span[(e + 1)..];
            if (!TryParseExponent(exponentText, out exponent))
            {
                return DynamoNumberFault.NotNumeric;
            }

            span = span[..e];
        }

        var dot = span.IndexOf('.');
        var integral = dot >= 0 ? span[..dot] : span;
        var fractional = dot >= 0 ? span[(dot + 1)..] : [];
        if (integral.Length == 0 && fractional.Length == 0)
        {
            return DynamoNumberFault.NotNumeric;
        }

        for (var i = 0; i < integral.Length; i++)
        {
            if (integral[i] is < '0' or > '9')
            {
                return DynamoNumberFault.NotNumeric;
            }
        }

        for (var i = 0; i < fractional.Length; i++)
        {
            if (fractional[i] is < '0' or > '9')
            {
                return DynamoNumberFault.NotNumeric;
            }
        }

        var totalDigits = integral.Length + fractional.Length;
        if (totalDigits > MaxTextDigits)
        {
            return DynamoNumberFault.NotNumeric;
        }

        // Count leading zeros across integral + fractional without allocating.
        var leading = 0;
        while (leading < integral.Length && integral[leading] == '0')
        {
            leading++;
        }

        if (leading == integral.Length)
        {
            var f = 0;
            while (f < fractional.Length && fractional[f] == '0')
            {
                f++;
            }

            leading += f;
        }

        if (leading == totalDigits)
        {
            if (exponent > MaxExponent)
            {
                return DynamoNumberFault.Overflow;
            }

            if (exponent < MinExponent)
            {
                return DynamoNumberFault.Underflow;
            }

            var canonicalZero = text!.Length == 1 && text[0] == '0';
            parsed = new ParsedSpan(false, integral, fractional, leading, 0, 0, canonicalZero);
            return DynamoNumberFault.None;
        }

        // Count trailing zeros from end of fractional + integral without allocating.
        var trailing = totalDigits;
        while (trailing > leading)
        {
            var idx = trailing - 1;
            var ch = idx >= integral.Length ? fractional[idx - integral.Length] : integral[idx];
            if (ch != '0')
            {
                break;
            }

            trailing--;
        }

        var sigDigits = trailing - leading;
        if (sigDigits > MaxSignificantDigits)
        {
            return DynamoNumberFault.Precision;
        }

        // An exponent near the ends of a long saturates rather than wrapping to the other end.
        var offset = (long)integral.Length - leading;
        var point = offset > 0 && exponent > long.MaxValue - offset ? long.MaxValue
            : offset < 0 && exponent < long.MinValue - offset ? long.MinValue
            : exponent + offset;

        if (point > MaxPoint)
        {
            return DynamoNumberFault.Overflow;
        }

        if (point < MinPoint)
        {
            return DynamoNumberFault.Underflow;
        }

        // Check whether text is already in canonical plain decimal form:
        // no '+', no exponent, no leading zeros (except single "0" before '.'),
        // no trailing zeros after '.', and '.' present iff fractional is non-empty.
        var alreadyCanonical = !hasExplicitPlus && !hasExponent
            && (dot < 0
                ? (integral.Length > 0 && integral[0] != '0')
                : (fractional.Length > 0
                    && fractional[^1] != '0'
                    && (integral.Length == 1 ? true : (integral.Length > 1 && integral[0] != '0'))));

        parsed = new ParsedSpan(negative, integral, fractional, leading, sigDigits, (int)point, alreadyCanonical);
        return DynamoNumberFault.None;
    }

    private static bool TryParseExponent(ReadOnlySpan<char> span, out long value)
    {
        value = 0;
        if (span.Length is 0 or > 20)
        {
            return false;
        }

        var neg = false;
        var i = 0;
        if (span[0] == '-')
        {
            neg = true;
            i = 1;
        }
        else if (span[0] == '+')
        {
            i = 1;
        }

        if (i == span.Length)
        {
            return false;
        }

        // Fast span-based signed long parse matching long.TryParse(..., NumberStyles.AllowLeadingSign).
        ulong acc = 0;
        var limit = neg ? (ulong)long.MaxValue + 1 : (ulong)long.MaxValue;
        for (; i < span.Length; i++)
        {
            var c = span[i];
            if (c is < '0' or > '9')
            {
                return false;
            }

            var digit = (uint)(c - '0');
            if (acc > (limit - digit) / 10)
            {
                return false;
            }

            acc = (acc * 10) + digit;
        }

        value = neg ? (acc == (ulong)long.MaxValue + 1 ? long.MinValue : -(long)acc) : (long)acc;
        return true;
    }

    /// <summary>
    /// Validates <paramref name="text"/> and produces its canonical decimal text without allocating
    /// when <paramref name="text"/> is already canonical (e.g. <c>"42"</c>, <c>"19.95"</c>, <c>"0"</c>).
    /// </summary>
    public static DynamoNumberFault TryCanonicalize(string text, out string canonical)
    {
        var fault = ParseSpan(text, out var parsed);
        if (fault != DynamoNumberFault.None)
        {
            canonical = string.Empty;
            return fault;
        }

        if (parsed.AlreadyCanonical)
        {
            canonical = text;
            return DynamoNumberFault.None;
        }

        if (parsed.IsZero)
        {
            canonical = "0";
            return DynamoNumberFault.None;
        }

        canonical = FormatCanonical(in parsed);
        return DynamoNumberFault.None;
    }

    /// <summary>
    /// Zero-allocation DynamoDB billed size for a number's text: a byte, a byte per pair of
    /// significant digits (paired either side of the decimal point), and a byte more when negative.
    /// </summary>
    public static long BilledSize(string text)
    {
        if (ParseSpan(text, out var parsed) != DynamoNumberFault.None)
        {
            return Encoding.UTF8.GetByteCount(text);
        }

        if (parsed.IsZero)
        {
            return 1;
        }

        static int Pair(int power) => power >= 0 ? power / 2 : -((1 - power) / 2);
        var pairs = Pair(parsed.Point - 1) - Pair(parsed.Point - parsed.SignificantDigits) + 1;
        return 1 + pairs + (parsed.Negative ? 1 : 0);
    }

    /// <summary>Zero-allocation numeric comparison of two number strings.</summary>
    public static bool TryCompare(string a, string b, out int order)
    {
        if (ParseSpan(a, out var pa) != DynamoNumberFault.None || ParseSpan(b, out var pb) != DynamoNumberFault.None)
        {
            order = 0;
            return false;
        }

        if (pa.Negative != pb.Negative)
        {
            order = pa.Negative ? -1 : 1;
            return true;
        }

        int magnitude;
        if (pa.IsZero || pb.IsZero)
        {
            magnitude = (pa.IsZero ? 0 : 1) - (pb.IsZero ? 0 : 1);
        }
        else
        {
            magnitude = pa.Point.CompareTo(pb.Point);
            if (magnitude == 0)
            {
                var len = Math.Min(pa.SignificantDigits, pb.SignificantDigits);
                for (var i = 0; i < len; i++)
                {
                    var da = pa.SignificantDigitAt(i);
                    var db = pb.SignificantDigitAt(i);
                    if (da != db)
                    {
                        magnitude = da.CompareTo(db);
                        break;
                    }
                }

                if (magnitude == 0)
                {
                    magnitude = pa.SignificantDigits.CompareTo(pb.SignificantDigits);
                }
            }
        }

        order = pa.Negative ? -magnitude : magnitude;
        return true;
    }

    /// <summary>Parses <paramref name="text"/>, returning why it is not a storable number, if it isn't.</summary>
    public static DynamoNumberFault Parse(string? text, out DynamoNumber number)
    {
        number = Zero;
        var fault = ParseSpan(text, out var parsed);
        if (fault != DynamoNumberFault.None)
        {
            return fault;
        }

        if (parsed.IsZero)
        {
            return DynamoNumberFault.None;
        }

        string digits;
        if (parsed.Fractional.Length == 0)
        {
            digits = parsed.Integral.Slice(parsed.LeadingZeros, parsed.SignificantDigits).ToString();
        }
        else if (parsed.LeadingZeros >= parsed.Integral.Length)
        {
            digits = parsed.Fractional.Slice(parsed.LeadingZeros - parsed.Integral.Length, parsed.SignificantDigits).ToString();
        }
        else
        {
            var chars = new char[parsed.SignificantDigits];
            for (var i = 0; i < parsed.SignificantDigits; i++)
            {
                chars[i] = parsed.SignificantDigitAt(i);
            }

            digits = new string(chars);
        }

        number = new DynamoNumber(parsed.Negative, digits, parsed.Point);
        return DynamoNumberFault.None;
    }

    private static string FormatCanonical(in ParsedSpan parsed)
    {
        var sigLen = parsed.SignificantDigits;
        var point = parsed.Point;
        var negOffset = parsed.Negative ? 1 : 0;

        if (point <= 0)
        {
            var zeros = -point;
            var totalLen = negOffset + 2 + zeros + sigLen;
            var chars = new char[totalLen];
            var pos = 0;
            if (parsed.Negative) chars[pos++] = '-';
            chars[pos++] = '0';
            chars[pos++] = '.';
            for (var i = 0; i < zeros; i++) chars[pos++] = '0';
            for (var i = 0; i < sigLen; i++) chars[pos++] = parsed.SignificantDigitAt(i);
            return new string(chars);
        }

        if (point >= sigLen)
        {
            var zeros = point - sigLen;
            var totalLen = negOffset + sigLen + zeros;
            var chars = new char[totalLen];
            var pos = 0;
            if (parsed.Negative) chars[pos++] = '-';
            for (var i = 0; i < sigLen; i++) chars[pos++] = parsed.SignificantDigitAt(i);
            for (var i = 0; i < zeros; i++) chars[pos++] = '0';
            return new string(chars);
        }

        {
            var totalLen = negOffset + sigLen + 1;
            var chars = new char[totalLen];
            var pos = 0;
            if (parsed.Negative) chars[pos++] = '-';
            for (var i = 0; i < point; i++) chars[pos++] = parsed.SignificantDigitAt(i);
            chars[pos++] = '.';
            for (var i = point; i < sigLen; i++) chars[pos++] = parsed.SignificantDigitAt(i);
            return new string(chars);
        }
    }

    /// <summary>The number exactly, as an integer scaled by a power of ten: <c>Mantissa × 10^Scale</c>.</summary>
    private (BigInteger Mantissa, int Scale) Scaled()
    {
        if (IsZero)
        {
            return (BigInteger.Zero, 0);
        }

        var mantissa = BigInteger.Parse(Digits, CultureInfo.InvariantCulture);
        return (Negative ? -mantissa : mantissa, Point - Digits.Length);
    }

    private static DynamoNumberFault FromScaled(BigInteger mantissa, int scale, out DynamoNumber number)
    {
        if (mantissa.IsZero)
        {
            number = Zero;
            return DynamoNumberFault.None;
        }

        var negative = mantissa.Sign < 0;
        var text = BigInteger.Abs(mantissa).ToString(CultureInfo.InvariantCulture);

        // A result past the largest magnitude overflows, however many digits it has.
        if (text.Length + scale > MaxPoint)
        {
            number = Zero;
            return DynamoNumberFault.Overflow;
        }

        var exponent = scale.ToString(CultureInfo.InvariantCulture);
        return Parse((negative ? "-" : "") + text + "E" + exponent, out number);
    }

    /// <summary>The sum, or why it can't be stored.</summary>
    public static DynamoNumberFault Add(DynamoNumber left, DynamoNumber right, out DynamoNumber sum)
    {
        var (a, aScale) = left.Scaled();
        var (b, bScale) = right.Scaled();
        var scale = Math.Min(aScale, bScale);
        a *= BigInteger.Pow(10, aScale - scale);
        b *= BigInteger.Pow(10, bScale - scale);
        return FromScaled(a + b, scale, out sum);
    }

    public DynamoNumber Negate() => IsZero ? this : new DynamoNumber(!Negative, Digits, Point);

    /// <summary>The form DynamoDB answers with: plain decimal notation, no exponent, no redundant zeros.</summary>
    public override string ToString()
    {
        if (IsZero)
        {
            return "0";
        }

        string magnitude;
        if (Point <= 0)
        {
            magnitude = "0." + new string('0', -Point) + Digits;
        }
        else if (Point >= Digits.Length)
        {
            magnitude = Digits + new string('0', Point - Digits.Length);
        }
        else
        {
            magnitude = Digits[..Point] + "." + Digits[Point..];
        }

        return Negative ? "-" + magnitude : magnitude;
    }

    /// <summary>The number as a double, for the few places DynamoDB needs an approximation (TTL).</summary>
    public double ToDouble() => double.Parse(ToString(), CultureInfo.InvariantCulture);

    public int CompareTo(DynamoNumber other)
    {
        if (Negative != other.Negative)
        {
            return Negative ? -1 : 1;
        }

        var magnitude = CompareMagnitude(this, other);
        return Negative ? -magnitude : magnitude;
    }

    private static int CompareMagnitude(DynamoNumber a, DynamoNumber b)
    {
        if (a.IsZero || b.IsZero)
        {
            return (a.IsZero ? 0 : 1) - (b.IsZero ? 0 : 1);
        }

        var point = a.Point.CompareTo(b.Point);
        return point != 0 ? point : string.CompareOrdinal(a.Digits, b.Digits);
    }

    public bool Equals(DynamoNumber other) => CompareTo(other) == 0;

    public override bool Equals(object? obj) => obj is DynamoNumber other && Equals(other);

    public override int GetHashCode() =>
        IsZero ? 0 : unchecked((StringComparer.Ordinal.GetHashCode(Digits) * 31 + Point) * 2 + (Negative ? 1 : 0));

    public static bool operator ==(DynamoNumber left, DynamoNumber right) => left.Equals(right);

    public static bool operator !=(DynamoNumber left, DynamoNumber right) => !left.Equals(right);

    public static bool operator <(DynamoNumber left, DynamoNumber right) => left.CompareTo(right) < 0;

    public static bool operator >(DynamoNumber left, DynamoNumber right) => left.CompareTo(right) > 0;

    public static bool operator <=(DynamoNumber left, DynamoNumber right) => left.CompareTo(right) <= 0;

    public static bool operator >=(DynamoNumber left, DynamoNumber right) => left.CompareTo(right) >= 0;
}
