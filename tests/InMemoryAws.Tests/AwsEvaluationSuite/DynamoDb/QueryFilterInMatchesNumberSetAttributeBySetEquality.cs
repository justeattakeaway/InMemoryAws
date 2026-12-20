// Translated from behavioral/dynamodb/check_query_filter_in_matches_number_set_attribute_by_set_equality.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.query-filter-in-matches-number-set-attribute-by-set-equality</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueryFilterInMatchesNumberSetAttributeBySetEquality
{
    private const string Check = "query-filter-in-matches-number-set-attribute-by-set-equality";

    /// <summary>
    /// A Query FilterExpression IN over a number-set attribute keeps exactly the items whose set
    /// equals a listed set by value, whatever the member order or numeric spelling; a subset,
    /// a superset and a string set with the same digits are filtered out after being read.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.query-filter-in-matches-number-set-attribute-by-set-equality")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-qins-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("lot", ScalarAttributeType.S), new AttributeDefinition("seq", ScalarAttributeType.N)],
            KeySchema = [new KeySchemaElement("lot", KeyType.HASH), new KeySchemaElement("seq", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var sizes = new (int Seq, AttributeValue Value)[]
        {
            (1, NS("12", "30")),
            (2, NS("30", "12.0")),
            (3, NS("12")),
            (4, NS("12", "30", "44")),
            (5, SS("12", "30")),
            (6, NS("7", "8")),
            (7, NS("8", "7")),
        };
        foreach (var (seq, value) in sizes)
        {
            await ddb.PutItemAsync(table, Item(("lot", S("lot-a")), ("seq", N(seq.ToString(CultureInfo.InvariantCulture))), ("sizes", value)));
        }

        await ddb.PutItemAsync(table, Item(("lot", S("lot-b")), ("seq", N("1")), ("sizes", NS("12", "30"))));

        var matched = new List<int>();
        var scanned = 0;
        var request = new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "lot = :lot",
            FilterExpression = "sizes IN (:pair, :other)",
            ExpressionAttributeValues = Item((":lot", S("lot-a")), (":pair", NS("30", "12")), (":other", NS("7", "8"))),
            ConsistentRead = true,
        };
        while (true)
        {
            var page = await ddb.QueryAsync(request);
            matched.AddRange(page.Items.Select(item => int.Parse(item["seq"].N, CultureInfo.InvariantCulture)));
            scanned += page.ScannedCount ?? 0;
            if (page.LastEvaluatedKey is not { Count: > 0 })
            {
                break;
            }

            request.ExclusiveStartKey = page.LastEvaluatedKey;
        }

        var kept = matched.Order().ToList();
        Ensure(kept.SequenceEqual([1, 2, 6, 7]), $"IN over the number sets kept seq {Py.Repr(kept)}, expected [1, 2, 6, 7]");
        Ensure(scanned == sizes.Length, $"the query read {scanned} items of the partition, expected {sizes.Length}");
    }
}
