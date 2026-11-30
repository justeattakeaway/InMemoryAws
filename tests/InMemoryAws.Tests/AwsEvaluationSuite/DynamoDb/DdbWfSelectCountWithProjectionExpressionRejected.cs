// Translated from behavioral/dynamodb/check_ddb_wf_select_count_with_projection_expression_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-select-count-with-projection-expression-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfSelectCountWithProjectionExpressionRejected
{
    private const string Check = "ddb-wf-select-count-with-projection-expression-rejected";

    /// <summary>
    /// Select=COUNT together with a ProjectionExpression is rejected on Query exactly as on Scan.
    /// Asking for only a count and also for specific attributes is contradictory; each parameter
    /// stays legal when the other is absent.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-select-count-with-projection-expression-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-sel-");
        var keyId = Rows[0].Id;
        QueryRequest Query(Select? select, string? projection) => new()
        {
            TableName = name,
            KeyConditionExpression = "id = :id",
            ExpressionAttributeValues = Item((":id", S(keyId))),
            Select = select,
            ProjectionExpression = projection,
            ConsistentRead = true,
        };

        var error = await FidelityContext.CaptureError(() => ddb.QueryAsync(Query(Select.COUNT, "id")))
            ?? throw Fail("the call SUCCEEDED; real AWS rejects it");
        Ensure(
            error.Code == "ValidationException",
            $"Select=COUNT with a ProjectionExpression on Query raised {Py.Repr(error.Code)}, " +
            "expected 'ValidationException'");
        const string expectedMessage =
            "1 validation error detected: Cannot specify the ProjectionExpression when choosing to " +
            "get only the Count";
        Ensure(error.Message == expectedMessage, $"expected the message {Py.Repr(expectedMessage)}, got {Py.Repr(error.Message)}");

        // The effect is absent: the contradictory request produced no reading of any kind.
        Ensure(
            (await ddb.QueryAsync(Query(Select.COUNT, null))).Count == 1,
            $"an independent Select=COUNT query for {Py.Repr(keyId)} no longer reports 1 after the " +
            "rejected query");

        // Positive control 1: Select=COUNT alone.
        var counted = await ddb.QueryAsync(Query(Select.COUNT, null));
        Ensure(counted.Count == 1, $"the Select=COUNT control returned {counted.Count}, expected 1");
        Ensure(
            counted.Items is null,
            $"the Select=COUNT control returned Items {Py.Repr(counted.Items)}, which a count-only " +
            "query must not");
        // Positive control 2: the ProjectionExpression alone.
        var projected = await ddb.QueryAsync(Query(null, "id"));
        Ensure(
            AllShaped(projected.Items, 1, "id"),
            $"the ProjectionExpression control returned {ShapesRepr(projected.Items)}, " +
            "expected id-only on the item -- each parameter is legal on its own");
    }
}
