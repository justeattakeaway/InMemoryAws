// Translated from behavioral/dynamodb/check_scan_filter_map_key_over_65535_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.scan-filter-map-key-over-65535-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScanFilterMapKeyOver65535CharactersRejected
{
    private const string Check = "scan-filter-map-key-over-65535-characters-rejected";
    private const int KeyMax = 65535;
    private const string TooLarge = "Attribute name is too large, must be less than 65536 bytes";

    /// <summary>
    /// A legacy ScanFilter EQ on a map with a 65535-character key matches only the item holding that
    /// exact map; a 65536-character or an empty map key is refused in the filter and in the item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.scan-filter-map-key-over-65535-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-mapkey-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var longKey = new string('k', KeyMax - 1) + "a";
        var nearKey = new string('k', KeyMax - 1) + "b";
        Ensure(longKey.Length == KeyMax, $"built a key of {longKey.Length} characters");
        await ddb.PutItemAsync(table, Item(("pk", S("at-limit")), ("doc", M((longKey, S("v"))))));
        await ddb.PutItemAsync(table, Item(("pk", S("neighbour")), ("doc", M((nearKey, S("v"))))));

        var matched = await ScanEq(ddb, table, M((longKey, S("v"))));
        Ensure(matched.SequenceEqual(["at-limit"]), $"EQ on the 65535-character map key matched {Py.Repr(matched)}");

        static string Accepted(string result) => $"expected the request to be refused, but it answered {result}";
        var got = (await Refusal(() => ScanEq(ddb, table, M(("", S("v")))), Accepted)).CodeAndMessage();
        Ensure(got == ("ValidationException", "Empty attribute name"), $"an empty map key gave {Py.Repr(got)}");

        var overKey = longKey + "k";
        got = (await Refusal(() => ScanEq(ddb, table, M((overKey, S("v")))), Accepted)).CodeAndMessage();
        Ensure(got == ("ValidationException", TooLarge), $"a 65536-character map key gave {Py.Repr(got)}");

        got = (await Refusal(() => ddb.PutItemAsync(table, Item(("pk", S("over")), ("doc", M((overKey, S("v")))))), Accepted)).CodeAndMessage();
        Ensure(
            got == ("ValidationException", $"1 validation error detected: {TooLarge}"),
            $"storing a 65536-character map key gave {Py.Repr(got)}");

        got = (await Refusal(() => ddb.PutItemAsync(table, Item(("pk", S("blank")), ("doc", M(("", S("v")))))), Accepted)).CodeAndMessage();
        Ensure(
            got == ("ValidationException", "1 validation error detected: Empty attribute name"),
            $"storing an empty map key gave {Py.Repr(got)}");

        foreach (var refused in new[] { "over", "blank" })
        {
            var stored = await ddb.ConsistentItem(table, Item(("pk", S(refused))));
            Ensure(stored is null, $"the refused item {Py.Repr(refused)} was stored");
        }
    }

    /// <summary>The check's <c>_scan_eq</c>: partition keys of every item whose <c>doc</c> map equals <paramref name="doc"/>, over every page.</summary>
    private static async Task<List<string>> ScanEq(IAmazonDynamoDB ddb, string table, AttributeValue doc)
    {
        var pages = await SeededTable.ScanAll(ddb, table, request => request.ScanFilter = new Dictionary<string, Condition>(StringComparer.Ordinal)
        {
            ["doc"] = new Condition { AttributeValueList = [doc], ComparisonOperator = ComparisonOperator.EQ },
        });
        return Sorted(pages.Items.Select(item => item["pk"].S));
    }
}
