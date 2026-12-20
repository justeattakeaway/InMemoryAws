// Translated from behavioral/dynamodb/check_query_filter_in_on_binary_set_selects_equal_sets_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.query-filter-in-on-binary-set-selects-equal-sets-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueryFilterInOnBinarySetSelectsEqualSetsOnly
{
    private const string Check = "query-filter-in-on-binary-set-selects-equal-sets-only";

    /// <summary>
    /// A Query FilterExpression `digest IN (...)` keeps an item whose Binary Set equals a listed set
    /// in any member order, and drops a subset, a superset, a List of the same bytes and an absent one.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.query-filter-in-on-binary-set-selects-equal-sets-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-qinbs-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("sk", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var rows = new (string Sk, AttributeValue? Digest)[]
        {
            ("pair", BS([0x5a], [0xe0, 0x01])),
            ("single", BS([0x5a])),
            ("triple", BS([0x5a], [0xe0, 0x01], [0x7f])),
            ("as-list", L(B(new byte[] { 0x5a }), B(new byte[] { 0xe0, 0x01 }))),
            ("bare", null),
        };
        foreach (var (sk, digest) in rows)
        {
            var item = Item(("pk", S("batch")), ("sk", S(sk)));
            if (digest is not null)
            {
                item["digest"] = digest;
            }

            await ddb.PutItemAsync(table, item);
        }

        // The equal set is listed with its members reversed; the other candidate matches nothing.
        var (kept, scanned) = await Filtered(ddb, table, BS([0x09]), BS([0xe0, 0x01], [0x5a]));
        Ensure(kept.SequenceEqual(["pair"]), $"IN (unrelated, reordered pair) kept {Py.Repr(kept)}, expected only 'pair'");
        Ensure(scanned == rows.Length, $"the filter scanned {scanned} items, expected all {rows.Length}");

        // Listing the one-member set as well admits that item too, and nothing else.
        (kept, _) = await Filtered(ddb, table, BS([0x5a]), BS([0x5a], [0xe0, 0x01]));
        Ensure(kept.SequenceEqual(["pair", "single"]), $"IN (single, pair) kept {Py.Repr(kept)}, expected 'pair' and 'single'");

        // Neither candidate equals any stored value: a String Set of the same text is not a Binary Set.
        (kept, scanned) = await Filtered(ddb, table, SS("Z"), BS([0x5a], [0xe0, 0x01], [0x7f], [0x80]));
        Ensure(kept.Count == 0, $"IN (string set, larger binary set) kept {Py.Repr(kept)}, expected none");
        Ensure(scanned == rows.Length, $"the empty filter result scanned {scanned} items, expected {rows.Length}");
    }

    /// <summary>Sort keys the IN filter keeps across every page, and the total items scanned.</summary>
    private static async Task<(List<string> Kept, int Scanned)> Filtered(IAmazonDynamoDB ddb, string table, AttributeValue first, AttributeValue second)
    {
        var kept = new List<string>();
        var scanned = 0;
        var request = new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "pk = :p",
            FilterExpression = "#d IN (:first, :second)",
            ExpressionAttributeNames = Names(("#d", "digest")),
            ExpressionAttributeValues = Item((":p", S("batch")), (":first", first), (":second", second)),
            ConsistentRead = true,
        };
        while (true)
        {
            var page = await ddb.QueryAsync(request);
            kept.AddRange(page.Items.Select(item => item["sk"].S));
            scanned += page.ScannedCount ?? 0;
            if (page.LastEvaluatedKey is not { Count: > 0 })
            {
                return (Sorted(kept), scanned);
            }

            request.ExclusiveStartKey = page.LastEvaluatedKey;
        }
    }
}
