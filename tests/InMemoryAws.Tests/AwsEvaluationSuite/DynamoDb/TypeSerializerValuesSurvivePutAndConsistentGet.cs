// Translated from behavioral/dynamodb/check_type_serializer_values_survive_put_and_consistent_get.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using System.Numerics;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.type-serializer-values-survive-put-and-consistent-get</summary>
[Category("AwsEvaluationSuite")]
public sealed class TypeSerializerValuesSurvivePutAndConsistentGet
{
    private const string Check = "type-serializer-values-survive-put-and-consistent-get";

    // 38 significant digits: the most a DynamoDB number holds without rounding.
    private const string Wide = "12345678901234567890.123456789012345678";
    private const string Largest = "9.9999999999999999999999999999999999999E+125";
    private const string Smallest = "1E-130";

    /// <summary>
    /// An item built by boto3's TypeSerializer (38-digit and edge-of-range numbers, every set type,
    /// nested maps and lists, NULL, empty string) reads back unchanged, numbers with zeroes trimmed;
    /// the largest number is graded by its stored value, not decoded by the deserializer.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.type-serializer-values-survive-put-and-consistent-get")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-typeser-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        // What TypeSerializer().serialize makes of the check's _sample(): a Decimal becomes str(Decimal).
        var original = Sample();
        await ddb.PutItemAsync(table, original);
        var stored = await ddb.ConsistentItem(table, Item(("pk", S("typed-record"))));
        Ensure(stored is not null, "the item just written was not returned by a consistent read: {}");
        Ensure(
            stored!.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(original.Keys),
            $"stored attribute names {Py.Repr(Sorted(stored.Keys))} differ from written {Py.Repr(Sorted(original.Keys))}");
        // The service keeps every one of the 38 digits and the range edges as written.
        Ensure(Py.Equal(stored["wide"], N(Wide)), $"a 38-digit number came back as {Py.Repr(stored["wide"])}");
        // The text form of a range edge is not fixed (plain or exponent); its value is.
        Ensure(
            stored["largest"].N is { } largest && Number(largest) == Number(Largest),
            $"the largest positive number came back as {Py.Repr(stored["largest"])}");
        Ensure(
            stored["smallest"].N is { } smallest && Number(smallest) == Number(Smallest),
            $"the smallest positive number came back as {Py.Repr(stored["smallest"])}");
        // Leading and trailing zeroes are trimmed from a stored number.
        Ensure(Py.Equal(stored["padded"], N("12.5")), $"a number sent as '12.5000' came back as {Py.Repr(stored["padded"])}, expected '12.5'");
        Ensure(Py.Equal(stored["nothing"], Null()), $"a NULL attribute came back as {Py.Repr(stored["nothing"])}");
        Ensure(Py.Equal(stored["blank"], S(string.Empty)), $"an empty string came back as {Py.Repr(stored["blank"])}");

        // TypeDeserializer's view: numbers by value, sets as sets, everything else as written.
        foreach (var (name, value) in original)
        {
            Ensure(Decodes(stored[name], value), $"attribute {Py.Repr(name)} decoded to {Py.Repr(stored[name])}, expected {Py.Repr(value)}");
        }

        Ensure(
            stored["words"].SS is not null && stored["blobs"].BS is not null,
            $"sets decoded as {Py.Repr(stored["words"])} and {Py.Repr(stored["blobs"])}");
    }

    private static Dictionary<string, AttributeValue> Sample() => Item(
        ("pk", S("typed-record")),
        ("wide", N(Wide)),
        ("largest", N(Largest)),
        ("smallest", N(Smallest)),
        ("negative", N("-0.25")),
        ("padded", N("12.5000")),
        ("flag", Bool(false)),
        ("nothing", Null()),
        ("blank", S(string.Empty)),
        ("raw", B(new byte[] { 0x00, 0xfe, 0x7f })),
        ("words", SS("amber", "teal", "été")),
        ("amounts", NS("3", "-7.125", "1E+20")),
        ("blobs", BS([0x01], [0x02, 0x03])),
        ("tree", M(("outer", M(
            ("inner", L(N("1"), S("two"), M(("three", L(Bool(true), Null(), B(new byte[] { 0x09 })))))),
            ("hollow_map", M()),
            ("hollow_list", L()))))));

    /// <summary>Whether <paramref name="stored"/> deserializes to the same Python value as <paramref name="written"/>.</summary>
    private static bool Decodes(AttributeValue stored, AttributeValue written)
    {
        if (written.N is not null)
        {
            return stored.N is not null && Number(stored.N) == Number(written.N);
        }

        if (written.S is not null)
        {
            return stored.S == written.S;
        }

        if (written.B is not null)
        {
            return stored.B is not null && Bytes(stored.B).AsSpan().SequenceEqual(Bytes(written.B));
        }

        if (written.SS is not null)
        {
            return stored.SS is not null && stored.SS.ToHashSet(StringComparer.Ordinal).SetEquals(written.SS);
        }

        if (written.NS is not null)
        {
            return stored.NS is not null && stored.NS.Select(Number).ToHashSet().SetEquals(written.NS.Select(Number));
        }

        if (written.BS is not null)
        {
            return stored.BS is not null &&
                stored.BS.Select(b => Convert.ToHexString(Bytes(b))).ToHashSet(StringComparer.Ordinal)
                    .SetEquals(written.BS.Select(b => Convert.ToHexString(Bytes(b))));
        }

        if (written.M is not null)
        {
            return stored.M is not null && stored.M.Count == written.M.Count &&
                written.M.All(entry => stored.M.TryGetValue(entry.Key, out var held) && Decodes(held, entry.Value));
        }

        if (written.L is not null)
        {
            return stored.L is not null && stored.L.Count == written.L.Count &&
                written.L.Zip(stored.L).All(pair => Decodes(pair.Second, pair.First));
        }

        if (written.NULL == true)
        {
            return stored.NULL == true;
        }

        return written.BOOL is { } flag && stored.BOOL == flag;
    }

    /// <summary>A number's value as (sign and significant digits, exponent of its last digit), so equal values compare equal.</summary>
    private static (BigInteger Digits, int Exponent) Number(string text)
    {
        var exponent = 0;
        var mark = text.IndexOfAny(['e', 'E']);
        if (mark >= 0)
        {
            exponent = int.Parse(text[(mark + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            text = text[..mark];
        }

        var point = text.IndexOf('.', StringComparison.Ordinal);
        if (point >= 0)
        {
            exponent -= text.Length - point - 1;
            text = text.Remove(point, 1);
        }

        var digits = BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        if (digits.IsZero)
        {
            return (BigInteger.Zero, 0);
        }

        while (digits % 10 == 0)
        {
            digits /= 10;
            exponent++;
        }

        return (digits, exponent);
    }
}
