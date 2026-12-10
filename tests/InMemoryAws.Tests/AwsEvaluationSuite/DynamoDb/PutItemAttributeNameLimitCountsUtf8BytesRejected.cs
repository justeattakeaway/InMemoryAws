// Translated from behavioral/dynamodb/check_put_item_attribute_name_limit_counts_utf8_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-attribute-name-limit-counts-utf8-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemAttributeNameLimitCountsUtf8BytesRejected
{
    private const string Check = "put-item-attribute-name-limit-counts-utf8-bytes-rejected";
    private const int LimitBytes = 65535;
    private const string OverMessage =
        "1 validation error detected: Attribute name is too large, must be less than 65536 bytes";

    private static readonly string Ice = char.ConvertFromUtf32(0x1F9CA);

    // Each pair holds names with an equal character count; only the byte count differs.
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["two-byte-fits"] = Repeat("é", 32767) + "z",
        ["two-byte-over"] = Repeat("é", 32768),
        ["four-byte-fits"] = Repeat(Ice, 16383) + "€",
        ["four-byte-over"] = Repeat(Ice, 16384),
    };

    /// <summary>
    /// An item attribute name is limited to 65535 UTF-8 bytes, not characters: a two- or four-byte
    /// name of 65535 bytes is stored and read back intact, and one with the same character count but
    /// 65536 bytes is refused and writes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-attribute-name-limit-counts-utf8-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-namebytes-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        foreach (var width in new[] { "two-byte", "four-byte" })
        {
            var (fits, over) = (Names[$"{width}-fits"], Names[$"{width}-over"]);
            Ensure(Chars(fits) == Chars(over), $"{width}: names differ in characters {Chars(fits)} vs {Chars(over)}");
            var sizes = (Bytes(fits), Bytes(over));
            Ensure(sizes == (LimitBytes, LimitBytes + 1), $"{width}: name byte sizes {Py.Repr(sizes)}");
            await ddb.PutItemAsync(table, Item(("pk", S($"{width}-fits")), (fits, N("1"))));
            var item = await Stored(ddb, table, $"{width}-fits");
            Ensure(item is not null, $"{width}: the item with a {LimitBytes}-byte name was not stored");
            var names = Sorted(item.Keys.Where(k => k != "pk"));
            var lengths = names.Select(Bytes).ToList();
            Ensure(
                lengths.SequenceEqual([LimitBytes]),
                $"{width}: stored attribute name byte lengths {Py.Repr(lengths)}, " +
                $"expected [{LimitBytes}]");
            Ensure(
                names[0] == fits && Py.Equal(item[fits], N("1")),
                $"{width}: the name did not read back intact ({Chars(names[0])} characters) " +
                $"or its value changed to {Py.Repr(item.GetValueOrDefault(fits))}");

            var got = (await Refusal(
                () => ddb.PutItemAsync(table, Item(("pk", S($"{width}-over")), (over, N("1")))),
                answer => $"the write was expected to be refused but was accepted: {answer}")).CodeAndMessage();
            Ensure(
                got == ("ValidationException", OverMessage),
                $"{width}: a {Chars(over)}-character, {LimitBytes + 1}-byte name gave {Py.Repr(got)}");
            var leaked = await Stored(ddb, table, $"{width}-over");
            Ensure(
                leaked is null,
                $"{width}: the refused item was stored anyway with keys {Py.Repr(leaked?.Keys.Select(Chars).Order().ToList())}");
        }
    }

    private static string Repeat(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();

    /// <summary>Python's <c>len(str)</c>: code points.</summary>
    private static int Chars(string text) => text.EnumerateRunes().Count();

    private static int Bytes(string text) => Encoding.UTF8.GetByteCount(text);

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string table, string pk) =>
        ddb.ConsistentItem(table, Item(("pk", S(pk))));
}
