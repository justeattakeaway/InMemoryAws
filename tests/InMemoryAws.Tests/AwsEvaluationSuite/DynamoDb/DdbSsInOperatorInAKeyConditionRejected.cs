// Translated from behavioral/dynamodb/check_ddb_ss_in_operator_in_a_key_condition_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-in-operator-in-a-key-condition-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsInOperatorInAKeyConditionRejected
{
    private const string Check = "ddb-ss-in-operator-in-a-key-condition-rejected";

    /// <summary>
    /// IN is legal in a FilterExpression but refused ValidationException in a Query's KeyConditionExpression.
    /// A key condition names exactly one partition key value; fetching several records takes one equality query per key.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-in-operator-in-a-key-condition-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "inkey");
        string[] targets = ["user-002", "user-004"];
        var vals = Item((":a", S(targets[0])), (":b", S(targets[1])));
        var want = IdsWhere(r => targets.Contains(r.Id));
        Ensure(want.SequenceEqual(targets), $"the seed should hold both target ids, found {ListRepr(want)}");

        var filtered = Ids((await ScanAll(ddb, name, r =>
        {
            r.FilterExpression = "id IN (:a, :b)";
            r.ExpressionAttributeValues = vals;
        })).Items);
        Ensure(filtered.SequenceEqual(want), $"the IN filter control returned {ListRepr(filtered)}, expected {ListRepr(want)}");

        var got = await Error(() => ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            KeyConditionExpression = "id IN (:a, :b)",
            ExpressionAttributeValues = vals,
        }));
        var expected = ("ValidationException", "Invalid KeyConditionExpression: Invalid operator used in KeyConditionExpression");
        Ensure(got == expected, $"IN in a key condition was answered {ErrorRepr(got)}, expected {ErrorRepr(expected)}");

        var perKey = new List<string>();
        foreach (var v in vals.Values)
        {
            var page = await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                ConsistentRead = true,
                KeyConditionExpression = "id = :a",
                ExpressionAttributeValues = Item((":a", v)),
            });
            perKey.AddRange(page.Items.Select(i => i["id"].S));
        }

        perKey.Sort(StringComparer.Ordinal);
        Ensure(perKey.SequenceEqual(want), $"one equality query per key returned {ListRepr(perKey)}, expected {ListRepr(want)}");
    }
}
