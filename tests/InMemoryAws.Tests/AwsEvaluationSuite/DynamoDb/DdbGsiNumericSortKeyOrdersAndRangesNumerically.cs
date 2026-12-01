// Translated from behavioral/dynamodb/check_ddb_gsi_numeric_sort_key_orders_and_ranges_numerically.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-numeric-sort-key-orders-and-ranges-numerically</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiNumericSortKeyOrdersAndRangesNumerically
{
    private const string Check = "ddb-gsi-numeric-sort-key-orders-and-ranges-numerically";

    /// <summary>
    /// A GSI numeric sort key orders ascending and descending, and range-filters with BETWEEN and
    /// <c>&gt;</c>, by numeric value rather than lexicographically, on CreationTime values where the two
    /// orders disagree.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-numeric-sort-key-orders-and-ranges-numerically")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-num-");
        // A seed chosen so numeric and lexicographic order DISAGREE, under one index partition.
        GsiRow[] rows =
        [
            new("CONT101", "TASK101", "BLOCKED", 9, "user1@example.com", "HIGH", "nine"),
            new("CONT102", "TASK102", "BLOCKED", 100, "user1@example.com", "HIGH", "one hundred"),
            new("CONT103", "TASK103", "BLOCKED", 1000, "user1@example.com", "HIGH", "one thousand"),
        ];
        await Seed(ctx, name, rows);
        var arrived = await PollIndexCount(ddb, name, "TaskStatus_CreationTime", rows.Length);
        Ensure(arrived == rows.Length, $"the index held {arrived} of {rows.Length} rows; without them indexed nothing below grades");

        Task<QueryResponse> Query(string condition, bool? forward, params (string, AttributeValue)[] values) =>
            ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = "TaskStatus_CreationTime",
                ScanIndexForward = forward,
                KeyConditionExpression = condition,
                ExpressionAttributeValues = Item(values),
            });
        static List<long> Times(QueryResponse r) => [.. r.Items.Select(i => long.Parse(i["CreationTime"].N, CultureInfo.InvariantCulture))];

        var ascending = await Query("TaskStatus = :s", true, (":s", S("BLOCKED")));
        var order = Times(ascending);
        Ensure(
            order.SequenceEqual([9L, 100L, 1000L]),
            $"ascending order on the numeric sort key is {Py.Repr(order)}, expected [9, 100, 1000]; the " +
            "lexicographic answer would be [100, 1000, 9]");
        var descending = await Query("TaskStatus = :s", false, (":s", S("BLOCKED")));
        Ensure(
            Times(descending).SequenceEqual([1000L, 100L, 9L]),
            $"descending order is {Py.Repr(Times(descending))}, expected [1000, 100, 9]");

        var ranged = await Query("TaskStatus = :s AND CreationTime BETWEEN :lo AND :hi", null,
            (":s", S("BLOCKED")), (":lo", N("10")), (":hi", N("999")));
        Ensure(
            Times(ranged).SequenceEqual([100L]),
            $"BETWEEN 10 AND 999 selected {Py.Repr(Times(ranged))}, expected [100] -- a string comparator would admit 1000 as well");
        var above = await Query("TaskStatus = :s AND CreationTime > :lo", null, (":s", S("BLOCKED")), (":lo", N("99")));
        Ensure(
            Times(above).Order().SequenceEqual([100L, 1000L]),
            $"> 99 selected {Py.Repr(Times(above).Order())}, expected " +
            "[100, 1000]; lexicographically \"9\" exceeds \"99\" and 1000 does not");
    }
}
