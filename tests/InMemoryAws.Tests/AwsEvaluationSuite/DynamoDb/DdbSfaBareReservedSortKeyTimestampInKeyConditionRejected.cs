// Translated from behavioral/dynamodb/check_ddb_sfa_bare_reserved_sort_key_timestamp_in_key_condition_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-bare-reserved-sort-key-timestamp-in-key-condition-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaBareReservedSortKeyTimestampInKeyConditionRejected
{
    private const string Check = "ddb-sfa-bare-reserved-sort-key-timestamp-in-key-condition-rejected";

    /// <summary>
    /// A Query naming the reserved sort key <c>timestamp</c> bare in its KeyConditionExpression is refused ValidationException.
    /// The key condition is validated against the reserved-word list like any expression; the aliased identical query answers.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-bare-reserved-sort-key-timestamp-in-key-condition-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "kc");
        await Seed(ctx, name);
        const string user = "user-002";
        Dictionary<string, AttributeValue> Vals() => Item((":id", S(user)), (":t", N("1700000000")));
        List<string> want =
        [
            .. SeedItems()
                .Where(i => i["id"].S == user && i.ContainsKey(Attr) && long.Parse(i["timestamp"].N, CultureInfo.InvariantCulture) >= 1700000000)
                .Select(i => i["id"].S)
                .Order(StringComparer.Ordinal),
        ];
        Ensure(want.SequenceEqual([user]), $"the seed-derived expectation moved: {TupleRepr(want)}");

        Task<QueryResponse> Aliased() => ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            ConsistentRead = true,
            KeyConditionExpression = "id = :id AND #ts >= :t",
            FilterExpression = "attribute_exists(#a)",
            ExpressionAttributeNames = Names(("#ts", "timestamp"), ("#a", Attr)),
            ExpressionAttributeValues = Vals(),
        });

        var good = await Aliased();
        Ensure(Ids(good.Items).SequenceEqual(want), $"the aliased control query returned {TupleRepr(Ids(good.Items))}, expected {TupleRepr(want)}");

        var got = await Error(() => ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            ConsistentRead = true,
            KeyConditionExpression = "id = :id AND timestamp >= :t",
            FilterExpression = "attribute_exists(#a)",
            ExpressionAttributeNames = Names(("#a", Attr)),
            ExpressionAttributeValues = Vals(),
        }));
        var expected = ("ValidationException",
            "Invalid KeyConditionExpression: Attribute name is a reserved keyword; reserved keyword: timestamp");
        Ensure(got == expected, $"the bare reserved sort key was answered {ErrorRepr(got)}, expected {ErrorRepr(expected)}");

        var again = await Aliased();
        Ensure(
            Ids(again.Items).SequenceEqual(want) && again.ScannedCount == 1,
            $"after the refusal the aliased query returned {TupleRepr(Ids(again.Items))} over " +
            $"{Py.Repr(again.ScannedCount)} examined items, expected {TupleRepr(want)} over 1");
    }
}
