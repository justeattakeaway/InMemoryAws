// Translated from behavioral/dynamodb/check_query_filter_name_substitute_over_65535_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.query-filter-name-substitute-over-65535-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueryFilterNameSubstituteOver65535CharactersRejected
{
    private const string Check = "query-filter-name-substitute-over-65535-characters-rejected";
    private const int LongestName = 65535;

    /// <summary>
    /// A Query filter naming an attribute through a 65535-character substitute keeps only the
    /// matching items; a 65536-character substitute refuses the Query outright.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.query-filter-name-substitute-over-65535-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-behav-qfn-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions =
            [
                new AttributeDefinition("pk", ScalarAttributeType.S),
                new AttributeDefinition("sk", ScalarAttributeType.N),
            ],
            KeySchema =
            [
                new KeySchemaElement("pk", KeyType.HASH),
                new KeySchemaElement("sk", KeyType.RANGE),
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);

        var longName = new string('f', LongestName);
        (string Sk, string? Colour)[] rows = [("1", "amber"), ("2", "teal"), ("3", "amber"), ("4", null)];
        foreach (var (sk, colour) in rows)
        {
            var item = Item(("pk", S("orders")), ("sk", N(sk)));
            if (colour is not null)
            {
                item[longName] = S(colour);
            }

            await ddb.PutItemAsync(name, item);
        }

        Task<QueryResponse> Filtered(string substitute) =>
            ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                KeyConditionExpression = "pk = :p",
                FilterExpression = "#c = :c",
                ExpressionAttributeValues = Item((":p", S("orders")), (":c", S("amber"))),
                ConsistentRead = true,
                ExpressionAttributeNames = Names(("#c", substitute)),
            });

        var kept = await Filtered(longName);
        Ensure(
            SortKeys(kept.Items).SequenceEqual(["1", "3"]),
            $"the {LongestName}-character filter name should keep sort keys 1 and 3; " +
            $"kept {Py.Repr(SortKeys(kept.Items))}");
        Ensure(
            (kept.Count, kept.ScannedCount) == (2, 4),
            "Count/ScannedCount should be 2/4 for the filtered Query; got " +
            $"{Py.Repr(kept.Count)}/{Py.Repr(kept.ScannedCount)}");

        var oneMore = longName + "f";
        var got = (await Refusal(
            () => Filtered(oneMore),
            result => $"expected a refusal, the call returned {Py.Repr(result[..Math.Min(300, result.Length)])}")).CodeAndMessage();
        var expected = (
            "ValidationException",
            $"Attribute name is too large, must be less than {LongestName + 1} bytes for key #c");
        Ensure(got == expected, $"a {oneMore.Length}-character substitute gave {Py.Repr(got)}, expected {Py.Repr(expected)}");

        var unfiltered = await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            KeyConditionExpression = "pk = :p",
            ExpressionAttributeValues = Item((":p", S("orders"))),
            ConsistentRead = true,
        });
        Ensure(
            SortKeys(unfiltered.Items).SequenceEqual(["1", "2", "3", "4"]),
            $"all four items should remain after the refused Query; read {Py.Repr(SortKeys(unfiltered.Items))}");
    }

    private static List<string> SortKeys(List<Dictionary<string, AttributeValue>>? items) =>
        Sorted((items ?? []).Select(i => i["sk"].N));
}
