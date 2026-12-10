// Translated from behavioral/dynamodb/check_gsi_multi_attribute_sort_key_orders_number_then_binary_components.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.gsi-multi-attribute-sort-key-orders-number-then-binary-components</summary>
[Category("AwsEvaluationSuite")]
public sealed class GsiMultiAttributeSortKeyOrdersNumberThenBinaryComponents
{
    private const string Check = "gsi-multi-attribute-sort-key-orders-number-then-binary-components";
    private const string Index = "by-score-then-chunk";

    // (pk, gsi partition, score, chunk): within one partition the index orders by score as a number,
    // then by chunk as unsigned bytes.
    private static readonly (string Pk, string Part, string Score, byte[] Chunk)[] Rows =
    [
        ("r-ten", "alpha", "10", [0x01]),
        ("r-two-ff", "alpha", "2", [0xff]),
        ("r-two-7f", "alpha", "2", [0x7f]),
        ("r-minus-three", "alpha", "-3", [0x80]),
        ("r-two-80", "alpha", "2", [0x80]),
        ("r-other", "beta", "2", [0x00]),
    ];

    private static readonly string[] Ascending = ["r-minus-three", "r-two-7f", "r-two-80", "r-two-ff", "r-ten"];

    /// <summary>
    /// A GSI sort key built from a Number and a Binary attribute orders items numerically on the
    /// first and by unsigned bytes on the second, reverses exactly when descending, and narrows by a
    /// BETWEEN on the second once the first is fixed by equality.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.gsi-multi-attribute-sort-key-orders-number-then-binary-components")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-msk-order-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new AttributeDefinition("pk", ScalarAttributeType.S),
                new AttributeDefinition("part", ScalarAttributeType.S),
                new AttributeDefinition("score", ScalarAttributeType.N),
                new AttributeDefinition("chunk", ScalarAttributeType.B),
            ],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema =
                    [
                        new KeySchemaElement("part", KeyType.HASH),
                        new KeySchemaElement("score", KeyType.RANGE),
                        new KeySchemaElement("chunk", KeyType.RANGE),
                    ],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        foreach (var (pk, part, score, blob) in Rows)
        {
            await ddb.PutItemAsync(table, Item(("pk", S(pk)), ("part", S(part)), ("score", N(score)), ("chunk", B(blob))));
        }

        Task<QueryResponse> Query(Action<QueryRequest> extra)
        {
            var request = new QueryRequest { TableName = table, IndexName = Index };
            extra(request);
            return ddb.QueryAsync(request);
        }

        static void Whole(QueryRequest r)
        {
            r.KeyConditionExpression = "part = :p";
            r.ExpressionAttributeValues = Item((":p", S("alpha")));
        }

        var up = await Until(ctx, () => Query(Whole), r => (r.Items?.Count ?? 0) == Ascending.Length);
        Ensure(
            Ids(up).SequenceEqual(Ascending),
            $"ascending index order was {Py.Repr(Ids(up))}, expected {Py.Repr(Ascending)} (score numeric, chunk unsigned)");
        var down = await Query(r =>
        {
            r.ScanIndexForward = false;
            Whole(r);
        });
        var reversed = Ascending.Reverse().ToList();
        Ensure(
            Ids(down).SequenceEqual(reversed),
            $"descending index order was {Py.Repr(Ids(down))}, expected {Py.Repr(reversed)}");
        var narrowed = await Query(r =>
        {
            r.KeyConditionExpression = "part = :p AND score = :s AND chunk BETWEEN :lo AND :hi";
            r.ExpressionAttributeValues = Item(
                (":p", S("alpha")), (":s", N("2")), (":lo", B([0x7f])), (":hi", B([0x80])));
        });
        Ensure(
            Ids(narrowed).SequenceEqual(["r-two-7f", "r-two-80"]),
            $"score = 2 AND chunk BETWEEN 0x7f AND 0x80 returned {Py.Repr(Ids(narrowed))}, " +
            "expected ['r-two-7f', 'r-two-80']");
        var above = await Query(r =>
        {
            r.KeyConditionExpression = "part = :p AND score > :s";
            r.ExpressionAttributeValues = Item((":p", S("alpha")), (":s", N("2")));
        });
        Ensure(Ids(above).SequenceEqual(["r-ten"]), $"score > 2 returned {Py.Repr(Ids(above))}, expected ['r-ten']");
    }

    private static List<string> Ids(QueryResponse page) => [.. (page.Items ?? []).Select(it => it["pk"].S)];

    /// <summary>Repeat <paramref name="read"/> until <paramref name="ok"/>(value); raise with the last value when the bound is spent.</summary>
    private static async Task<QueryResponse> Until(
        FidelityContext ctx, Func<Task<QueryResponse>> read, Func<QueryResponse, bool> ok, double capSeconds = 180.0, double everySeconds = 2.0)
    {
        var stop = FidelityTime.UtcNow + TimeSpan.FromSeconds(capSeconds);
        while (true)
        {
            var value = await read();
            if (ok(value))
            {
                return value;
            }

            if (FidelityTime.UtcNow >= stop || ctx.TimeLeftSeconds <= everySeconds + 30)
            {
                throw Fail($"condition never held; last value {Py.Repr(value.Items)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(everySeconds));
        }
    }
}
