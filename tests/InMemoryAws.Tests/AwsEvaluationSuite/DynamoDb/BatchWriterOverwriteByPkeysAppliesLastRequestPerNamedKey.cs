// Translated from behavioral/dynamodb/check_batch_writer_overwrite_by_pkeys_applies_last_request_per_named_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-writer-overwrite-by-pkeys-applies-last-request-per-named-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriterOverwriteByPkeysAppliesLastRequestPerNamedKey
{
    private const string Check = "batch-writer-overwrite-by-pkeys-applies-last-request-per-named-key";

    // (op, pk, sk, label) in the order handed to the writer; "del" carries no label.
    private static readonly (string Op, string Pk, int Sk, string? Label)[] FullKeySteps =
    [
        ("put", "north", 1, "first"),
        ("put", "north", 1, "second"),
        ("put", "north", 2, "doomed"),
        ("del", "north", 2, null),
        ("del", "north", 3, null),
        ("put", "north", 3, "revived"),
        ("put", "north", 4, "replaced"),
        ("del", "north", 4, null),
        ("put", "south", 1, "other-partition"),
        ("put", "north", 5, "sibling"),
    ];

    // Items present before the writer runs: one the writer deletes then re-puts, one it deletes.
    private static readonly (string Pk, int Sk, string Label)[] Seeded = [("north", 3, "seed"), ("north", 4, "seed")];

    // Two different items that share only the partition key value.
    private static readonly (string Op, string Pk, int Sk, string? Label)[] PkOnlySteps =
    [
        ("put", "east", 1, "older"),
        ("put", "east", 2, "newer"),
    ];

    /// <summary>
    /// A BatchWriter with overwrite_by_pkeys sends only the last put or delete per named key, so the
    /// table holds exactly that outcome; naming only the partition key drops an earlier distinct item.
    ///
    /// Reference: https://docs.aws.amazon.com/boto3/latest/reference/services/dynamodb/table/batch_writer.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_BatchWriteItem.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-writer-overwrite-by-pkeys-applies-last-request-per-named-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-bwlast-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("sk", ScalarAttributeType.N)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        foreach (var (pk, sk, label) in Seeded)
        {
            await ddb.PutItemAsync(table, Labelled(pk, sk, label));
        }

        var seeded = Seeded.ToDictionary(s => (s.Pk, s.Sk), s => s.Label);
        Ensure(Py.Equal(await Contents(ddb, table), seeded), "the seeded items were not read back as written");

        // A put and a delete of one key in a single BatchWriteItem would be refused as duplicates,
        // so this flush succeeding already shows only one request per key was sent.
        await Send(ddb, table, FullKeySteps, ["pk", "sk"]);
        var afterFull = await Contents(ddb, table);
        var wantFull = Expected(seeded, FullKeySteps, ["pk", "sk"]);
        Ensure(
            Py.Equal(afterFull, wantFull),
            $"after deduplicating on pk and sk the table holds {SortedItems(afterFull)}, " +
            $"expected {SortedItems(wantFull)}");
        Ensure(
            afterFull.GetValueOrDefault(("north", 1)) == "second",
            $"the later of two puts did not win: {Py.Repr(afterFull.GetValueOrDefault(("north", 1)))}");
        foreach (var gone in new[] { ("north", 2), ("north", 4) })
        {
            Ensure(!afterFull.ContainsKey(gone), $"a key whose last request was a delete is present: {Py.Repr(gone)}");
        }

        Ensure(
            afterFull.GetValueOrDefault(("north", 3)) == "revived",
            $"a put after a delete of a stored item left {Py.Repr(afterFull.GetValueOrDefault(("north", 3)))}");

        // Deduplicating on the partition key alone treats two distinct items as one request.
        await Send(ddb, table, PkOnlySteps, ["pk"]);
        var afterPk = await Contents(ddb, table);
        var wantPk = Expected(afterFull, PkOnlySteps, ["pk"]);
        Ensure(
            Py.Equal(afterPk, wantPk),
            $"after deduplicating on pk alone the table holds {SortedItems(afterPk)}, " +
            $"expected {SortedItems(wantPk)}");
        Ensure(
            !afterPk.ContainsKey(("east", 1)) && afterPk.GetValueOrDefault(("east", 2)) == "newer",
            $"items under partition 'east': {Py.Repr(afterPk.Keys.Where(k => k.Pk == "east").Order().ToList())}");
    }

    private static Dictionary<string, AttributeValue> Key(string pk, int sk) =>
        Item(("pk", S(pk)), ("sk", N(sk.ToString(CultureInfo.InvariantCulture))));

    private static Dictionary<string, AttributeValue> Labelled(string pk, int sk, string label)
    {
        var item = Key(pk, sk);
        item["label"] = S(label);
        return item;
    }

    private static Task Send(IAmazonDynamoDB ddb, string table, (string Op, string Pk, int Sk, string? Label)[] steps, string[] dedupe) =>
        DynamoDbBotoBatchWriter.Use(
            ddb,
            table,
            async writer =>
            {
                foreach (var (op, pk, sk, label) in steps)
                {
                    if (op == "put")
                    {
                        await writer.PutItem(Labelled(pk, sk, label!));
                    }
                    else
                    {
                        await writer.DeleteItem(Key(pk, sk));
                    }
                }
            },
            overwriteByPkeys: dedupe);

    /// <summary>The table after the buffered requests, the last one per <paramref name="dedupe"/> value kept.</summary>
    private static Dictionary<(string Pk, int Sk), string> Expected(
        Dictionary<(string Pk, int Sk), string> start, (string Op, string Pk, int Sk, string? Label)[] steps, string[] dedupe)
    {
        var last = new List<(string Values, (string Op, string Pk, int Sk, string? Label) Step)>();
        foreach (var step in steps)
        {
            var values = Py.Repr(dedupe.Select(name => name == "pk" ? (object)step.Pk : step.Sk).ToList());
            last.RemoveAll(l => l.Values == values);
            last.Add((values, step));
        }

        var state = new Dictionary<(string Pk, int Sk), string>(start);
        foreach (var (_, (op, pk, sk, label)) in last)
        {
            if (op == "put")
            {
                state[(pk, sk)] = label!;
            }
            else
            {
                state.Remove((pk, sk));
            }
        }

        return state;
    }

    private static async Task<Dictionary<(string Pk, int Sk), string>> Contents(IAmazonDynamoDB ddb, string table) =>
        (await SeededTable.ScanAll(ddb, table)).Items.ToDictionary(
            item => (item["pk"].S, int.Parse(item["sk"].N, CultureInfo.InvariantCulture)),
            item => item["label"].S);

    private static string SortedItems(Dictionary<(string Pk, int Sk), string> contents) =>
        Py.Repr(contents.OrderBy(e => e.Key.Pk, StringComparer.Ordinal).ThenBy(e => e.Key.Sk).Select(e => (e.Key, e.Value)).ToList());
}
