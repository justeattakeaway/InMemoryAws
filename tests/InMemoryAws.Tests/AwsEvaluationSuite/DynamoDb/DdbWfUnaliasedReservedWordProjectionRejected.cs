// Translated from behavioral/dynamodb/check_ddb_wf_unaliased_reserved_word_projection_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-unaliased-reserved-word-projection-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfUnaliasedReservedWordProjectionRejected
{
    private const string Check = "ddb-wf-unaliased-reserved-word-projection-rejected";

    /// <summary>
    /// A bare reserved word (<c>status</c>) in BatchGetItem's per-table ProjectionExpression is
    /// rejected with the exact message; aliased, every requested key projects it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-unaliased-reserved-word-projection-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-resv-");
        var keys = Rows.Select(KeyOf).ToList();

        var error = await FidelityContext.CaptureError(() => ddb.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new(StringComparer.Ordinal)
            {
                [name] = new KeysAndAttributes { Keys = keys, ProjectionExpression = "id,status", ConsistentRead = true },
            },
        })) ?? throw Fail("the call SUCCEEDED and returned a response; real AWS rejects it");
        Ensure(
            error.Code == "ValidationException",
            $"an unaliased reserved word in BatchGetItem's ProjectionExpression raised {Py.Repr(error.Code)}, " +
            "expected 'ValidationException'");
        const string expected = "Invalid ProjectionExpression: Attribute name is a reserved keyword; reserved keyword: status";
        Ensure(error.Message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(error.Message)}");

        // The aliased form resolves `#s` for every requested key, not just one.
        var ok = await ddb.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new(StringComparer.Ordinal)
            {
                [name] = new KeysAndAttributes
                {
                    Keys = keys,
                    ProjectionExpression = "id,#s",
                    ExpressionAttributeNames = Names(("#s", "status")),
                    ConsistentRead = true,
                },
            },
        });
        Ensure(
            ok.UnprocessedKeys is not { Count: > 0 },
            $"the aliased BatchGetItem left {Py.Repr(ok.UnprocessedKeys)} unprocessed, expected none");
        var items = ok.Responses[name];
        Ensure(items.Count == Rows.Count, $"the aliased BatchGetItem returned {items.Count} items, expected {Rows.Count}");
        Ensure(
            AllShaped(items, Rows.Count, "id", "status"),
            $"the aliased BatchGetItem items carry attributes {ShapesRepr(items)}, expected id+status on every item");
        var got = items.ToDictionary(i => i["id"].S, i => i["status"].S, StringComparer.Ordinal);
        var want = Rows.ToDictionary(r => r.Id, r => r.Status, StringComparer.Ordinal);
        Ensure(
            Py.Equal(got, want),
            $"the aliased BatchGetItem returned statuses {Py.Repr(got)}, expected {Py.Repr(want)} -- `#s` must " +
            "resolve to the reserved attribute `status` for every requested key");
    }
}
