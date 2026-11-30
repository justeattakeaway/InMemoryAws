// Translated from behavioral/dynamodb/check_ddb_wf_query_without_partition_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-query-without-partition-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfQueryWithoutPartitionKeyRejected
{
    private const string Check = "ddb-wf-query-without-partition-key-rejected";

    /// <summary>
    /// A base-table Query keyed on a non-key, unindexed attribute is rejected by exact message;
    /// the identical predicate is legal as a Scan filter and Query still works on the real key.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-query-without-partition-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-qkey-");

        var (code, message) = await Error(() => ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            KeyConditionExpression = "workflowId = :w",
            ExpressionAttributeValues = Item((":w", S("wf-alpha"))),
        }));
        Ensure(
            code == "ValidationException",
            $"a Query keyed on the non-key attribute `workflowId` raised {Py.Repr(code)}, expected " +
            "'ValidationException'");
        const string expected = "Query condition missed key schema element: id";
        Ensure(message == expected, $"expected the exact message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // The effect is absent: no read happened, so nothing about the estate changed.
        var count = (await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true })).Count;
        Ensure(count == Rows.Count, $"the table no longer holds {Rows.Count} items after the rejected query");

        // Two positive controls: the same predicate as a Scan FILTER, and a Query on the real key.
        var filtered = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            FilterExpression = "workflowId = :w",
            ExpressionAttributeValues = Item((":w", S("wf-alpha"))),
            ConsistentRead = true,
        });
        var alpha = Rows.Count(r => r.WorkflowId == "wf-alpha");
        Ensure(
            filtered.Count == alpha,
            $"the Scan control with the identical predicate returned {filtered.Count} items, " +
            $"expected {alpha} -- the predicate is legal, only Query's use of it is not");
        var keyed = await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            KeyConditionExpression = "id = :i",
            ExpressionAttributeValues = Item((":i", S("web-001"))),
        });
        Ensure(keyed.Count == 1, $"the Query control on the real partition key returned {keyed.Count} items, expected 1");
    }
}
