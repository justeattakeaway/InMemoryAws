// Translated from behavioral/dynamodb/check_ddb_gsi_query_naming_an_absent_index_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-query-naming-an-absent-index-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiQueryNamingAnAbsentIndexRejected
{
    private const string Check = "ddb-gsi-query-naming-an-absent-index-rejected";

    /// <summary>
    /// Querying an index the table does not have raises ValidationException naming the index, not
    /// a quiet scan of the base table with none of the index's key semantics.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-query-naming-an-absent-index-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-noidx-");
        await Seed(ctx, name);

        // Break exactly one thing: a plausible index name the table does not carry.
        const string badIndex = "TaskStatus";
        var got = await Error(() => ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            IndexName = badIndex,
            KeyConditionExpression = "TaskStatus = :st",
            ExpressionAttributeValues = Item((":st", S("BLOCKED"))),
        }));
        Ensure(
            got == ("ValidationException", $"The table does not have the specified index: {badIndex}"),
            $"a query against an absent index raised {ErrorRepr(got)}, expected " +
            $"('ValidationException', 'The table does not have the specified index: {badIndex}')");

        // The effect is absent: nothing was read and the table is unchanged.
        var count = await Count(ddb, name);
        Ensure(count == Records.Count, $"the table holds {count} items after the rejected query, expected {Records.Count}");

        // Positive control 1: the REAL index of that name resolves.
        var arrived = await PollIndexCount(ddb, name, "TaskStatus_CreationTime", Records.Count);
        Ensure(arrived == Records.Count, $"the index held {arrived} of {Records.Count} items, so the control cannot run");
        var blocked = Records.Where(r => r.TaskStatus == "BLOCKED").ToList();
        var ok = await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            IndexName = "TaskStatus_CreationTime",
            KeyConditionExpression = "TaskStatus = :st",
            ExpressionAttributeValues = Item((":st", S("BLOCKED"))),
        });
        Ensure(
            ok.Count == blocked.Count,
            $"the control query on the real index returned {Py.Repr(ok.Count)} items, expected " +
            $"{blocked.Count} -- the predicate is right, only the index name was not");
        // Positive control 2: the same predicate as a base-table SCAN filter also works, so the
        // rejection above is about index resolution and not about the predicate.
        var filtered = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            Select = Select.COUNT,
            FilterExpression = "TaskStatus = :st",
            ExpressionAttributeValues = Item((":st", S("BLOCKED"))),
            ConsistentRead = true,
        });
        Ensure(filtered.Count == blocked.Count, $"the base-table filter control returned {Py.Repr(filtered.Count)}, expected {blocked.Count}");
    }
}
