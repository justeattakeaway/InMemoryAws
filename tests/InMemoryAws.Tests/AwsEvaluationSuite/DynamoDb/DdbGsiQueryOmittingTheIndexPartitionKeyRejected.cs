// Translated from behavioral/dynamodb/check_ddb_gsi_query_omitting_the_index_partition_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-query-omitting-the-index-partition-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiQueryOmittingTheIndexPartitionKeyRejected
{
    private const string Check = "ddb-gsi-query-omitting-the-index-partition-key-rejected";

    /// <summary>
    /// A Query keyed on a GSI's sort key alone is refused, naming the missing partition key --
    /// while the identical predicate is legal both as a Scan filter and once the partition key is
    /// supplied, so the rejection is about Query's key contract and not about the expression itself.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-query-omitting-the-index-partition-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-nopk-");
        await Seed(ctx, name);
        var floor = Records[9].CreationTime;
        var floorText = floor.ToString(CultureInfo.InvariantCulture);

        // Break exactly one thing: drop the TaskStatus partition-key condition.
        var (code, message) = await Error(() => ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            IndexName = "TaskStatus_CreationTime",
            KeyConditionExpression = "CreationTime > :lo",
            ExpressionAttributeValues = Item((":lo", N(floorText))),
        }));
        Ensure(code == "ValidationException", $"a sort-key-only condition on an index raised {Py.Repr(code)}, expected 'ValidationException'");
        Ensure(
            message == "Query condition missed key schema element: TaskStatus",
            $"a sort-key-only condition on an index raised {Py.Repr(message)}");

        // The effect is absent: nothing was read.
        var count = await Count(ddb, name);
        Ensure(count == Records.Count, $"the table holds {count} items after the rejected query, expected {Records.Count}");

        // Positive control 1: the same predicate with the partition key supplied.
        var arrived = await PollIndexCount(ddb, name, "TaskStatus_CreationTime", Records.Count);
        Ensure(arrived == Records.Count, $"the index held {arrived} of {Records.Count} items, so the controls cannot run");
        var want = Records.Where(r => r.TaskStatus == "BLOCKED" && r.CreationTime > floor).ToList();
        var ok = await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            IndexName = "TaskStatus_CreationTime",
            KeyConditionExpression = "TaskStatus = :st AND CreationTime > :lo",
            ExpressionAttributeValues = Item((":st", S("BLOCKED")), (":lo", N(floorText))),
        });
        Ensure(
            ok.Count == want.Count,
            $"the control query returned {Py.Repr(ok.Count)} items, expected {want.Count} -- supplying the " +
            "index partition key is the only thing that changed");
        // Positive control 2: as an index SCAN filter the partition-free predicate is legal, which is
        // what makes the rejection above about Query's key contract and not about the expression.
        var scanned = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            IndexName = "TaskStatus_CreationTime",
            Select = Select.COUNT,
            FilterExpression = "CreationTime > :lo",
            ExpressionAttributeValues = Item((":lo", N(floorText))),
        });
        var across = Records.Count(r => r.CreationTime > floor);
        Ensure(scanned.Count == across, $"the index-scan control counted {Py.Repr(scanned.Count)}, expected {across}");
    }
}
