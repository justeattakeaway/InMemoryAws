// Translated from behavioral/dynamodb/check_scan_keys_only_lsi_serves_index_data_and_fetches_unprojected_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.scan-keys-only-lsi-serves-index-data-and-fetches-unprojected-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScanKeysOnlyLsiServesIndexDataAndFetchesUnprojectedAttributes
{
    private const string Check = "scan-keys-only-lsi-serves-index-data-and-fetches-unprojected-attributes";
    private const string Lsi = "by-shelf";

    /// <summary>
    /// A Scan of a KEYS_ONLY local secondary index returns every item the index holds with only
    /// key attributes, skips items lacking the index sort key, and Select=ALL_ATTRIBUTES or a
    /// ProjectionExpression naming an unprojected attribute fetches it from the table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.scan-keys-only-lsi-serves-index-data-and-fetches-unprojected-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-lsiscan-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions =
            [
                new AttributeDefinition("aisle", ScalarAttributeType.S),
                new AttributeDefinition("slot", ScalarAttributeType.S),
                new AttributeDefinition("shelf", ScalarAttributeType.N),
            ],
            KeySchema = [new KeySchemaElement("aisle", KeyType.HASH), new KeySchemaElement("slot", KeyType.RANGE)],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = Lsi,
                    KeySchema = [new KeySchemaElement("aisle", KeyType.HASH), new KeySchemaElement("shelf", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);

        Dictionary<string, AttributeValue>[] rows =
        [
            Item(("aisle", S("A1")), ("slot", S("s1")), ("shelf", N("3")), ("label", S("jar"))),
            Item(("aisle", S("A1")), ("slot", S("s2")), ("shelf", N("1")), ("label", S("tin"))),
            Item(("aisle", S("B7")), ("slot", S("s3")), ("shelf", N("2")), ("label", S("box"))),
            Item(("aisle", S("B7")), ("slot", S("s4")), ("label", S("bag"))),
        ];
        foreach (var row in rows)
        {
            await ddb.PutItemAsync(name, row);
        }

        var tableScan = await ddb.ScanAsync(new ScanRequest { TableName = name, ConsistentRead = true });
        Ensure(
            Sorted(BySortKey(tableScan.Items).Keys).SequenceEqual(["s1", "s2", "s3", "s4"]),
            $"a Scan of the table returned {Py.Repr(tableScan.Items)}");
        var plain = await ddb.ScanAsync(new ScanRequest { TableName = name, IndexName = Lsi, ConsistentRead = true });
        var seen = BySortKey(plain.Items);
        Ensure(
            Sorted(seen.Keys).SequenceEqual(["s1", "s2", "s3"]),
            $"a Scan of the index returned slots {Py.Repr(Sorted(seen.Keys))}; the item without 'shelf' must be absent");
        Ensure(
            plain.Count == 3 && plain.ScannedCount == 3,
            $"index Scan Count/ScannedCount were {Py.Repr(plain.Count)}/{Py.Repr(plain.ScannedCount)}, expected 3/3");
        foreach (var (slot, item) in seen)
        {
            Ensure(
                Sorted(item.Keys).SequenceEqual(["aisle", "shelf", "slot"]),
                $"index Scan item {Py.Repr(slot)} carried {Py.Repr(Sorted(item.Keys))}; a KEYS_ONLY index holds only keys");
        }

        var fetched = BySortKey((await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            IndexName = Lsi,
            Select = Select.ALL_ATTRIBUTES,
            ConsistentRead = true,
        })).Items);
        Ensure(
            Sorted(fetched.Keys).SequenceEqual(["s1", "s2", "s3"]),
            $"Select=ALL_ATTRIBUTES on the index returned slots {Py.Repr(Sorted(fetched.Keys))}");
        var wantLabels = new Dictionary<string, string?> { ["s1"] = "jar", ["s2"] = "tin", ["s3"] = "box" };
        var gotLabels = fetched.ToDictionary(e => e.Key, e => e.Value.GetValueOrDefault("label")?.S);
        Ensure(
            Py.Equal(gotLabels, wantLabels),
            $"Select=ALL_ATTRIBUTES labels were {Py.Repr(gotLabels)}, expected the table's {Py.Repr(wantLabels)}");

        var named = BySortKey((await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            IndexName = Lsi,
            ConsistentRead = true,
            ProjectionExpression = "slot, label",
        })).Items);
        var namedShapes = named.ToDictionary(e => e.Key, e => Sorted(e.Value.Keys));
        Ensure(
            Py.Equal(namedShapes, new Dictionary<string, List<string>>
            {
                ["s1"] = ["label", "slot"],
                ["s2"] = ["label", "slot"],
                ["s3"] = ["label", "slot"],
            }),
            $"a ProjectionExpression Scan of the index returned {Py.Repr(named)}");
        Ensure(
            Py.Equal(named.ToDictionary(e => e.Key, e => (string?)e.Value["label"].S), wantLabels),
            $"the projected labels were {Py.Repr(named)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = Item(("aisle", S("B7")), ("slot", S("s4"))),
            UpdateExpression = "SET shelf = :n",
            ExpressionAttributeValues = Item((":n", N("5"))),
        });
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(30);
        Dictionary<string, Dictionary<string, AttributeValue>> after;
        while (true)
        {
            after = BySortKey((await ddb.ScanAsync(new ScanRequest { TableName = name, IndexName = Lsi, ConsistentRead = true })).Items);
            if (after.ContainsKey("s4"))
            {
                break;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"s4 never entered the index: {Py.Repr(Sorted(after.Keys))}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Ensure(
            Py.Equal(after["s4"], Item(("aisle", S("B7")), ("slot", S("s4")), ("shelf", N("5")))),
            $"the item given a shelf appears in the index as {Py.Repr(after["s4"])}");
    }

    private static Dictionary<string, Dictionary<string, AttributeValue>> BySortKey(List<Dictionary<string, AttributeValue>>? items) =>
        (items ?? []).ToDictionary(i => i["slot"].S);
}
