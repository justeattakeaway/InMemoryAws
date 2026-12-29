// Translated from behavioral/dynamodb/check_batch_execute_statement_begins_with_binary_set_parameter_fails_only_its_statement.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-execute-statement-begins-with-binary-set-parameter-fails-only-its-statement</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchExecuteStatementBeginsWithBinarySetParameterFailsOnlyItsStatement
{
    private const string Check = "batch-execute-statement-begins-with-binary-set-parameter-fails-only-its-statement";
    private static readonly byte[] Signature = [0x89, .. "PNG"u8];

    /// <summary>
    /// In one BatchExecuteStatement, an UPDATE whose begins_with takes a Binary Set parameter fails
    /// in its own response entry and leaves its item alone, while the Binary-prefix UPDATE beside it applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_BatchExecuteStatement.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.beginswith.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-execute-statement-begins-with-binary-set-parameter-fails-only-its-statement")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bxbs-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        byte[] header = [.. Signature, .. "\r\n"u8];
        var rows = new Dictionary<string, Dictionary<string, AttributeValue>>(StringComparer.Ordinal)
        {
            ["frame-a"] = Item(("pk", S("frame-a")), ("hdr", B(header)), ("seen", Bool(false))),
            ["frame-b"] = Item(("pk", S("frame-b")), ("hdr", B(header)), ("seen", Bool(false))),
        };
        foreach (var item in rows.Values)
        {
            await ddb.PutItemAsync(table, item);
        }

        string Mark(string pk) => $"UPDATE \"{table}\" SET seen = true WHERE pk = '{pk}' AND begins_with(hdr, ?)";

        var output = (await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest
        {
            Statements =
            [
                new BatchStatementRequest { Statement = Mark("frame-a"), Parameters = [BS(Signature)] },
                new BatchStatementRequest { Statement = Mark("frame-b"), Parameters = [B(Signature)] },
            ],
        })).Responses;
        Ensure(output.Count == 2, $"two statements produced {output.Count} response entries: {Py.Repr(output.Select(r => (r.Error?.Code?.Value, r.Error?.Message)).ToList())}");

        var err = output[0].Error;
        Ensure(err is not null, $"the Binary Set parameter statement reported no error: {Py.Repr(output[0].Item)}");
        var got = (err.Code?.Value, err.Message);
        Ensure(
            got == (
                "ValidationError",
                "Incorrect operand type for operator or function; operator or function: begins_with, operand type: BS"),
            $"the Binary Set parameter statement's entry carried {Py.Repr(got)}");
        Ensure(output[1].Error is null, $"the Binary-prefix statement reported an error: {Py.Repr((output[1].Error?.Code?.Value, output[1].Error?.Message))}");

        var first = await ddb.ConsistentItem(table, Item(("pk", S("frame-a"))));
        Ensure(Py.Equal(first, rows["frame-a"]), $"the failed statement's item reads {Py.Repr(first)}, expected it unchanged");
        var second = await ddb.ConsistentItem(table, Item(("pk", S("frame-b"))));
        var want = rows["frame-b"].With(("seen", Bool(true)));
        Ensure(Py.Equal(second, want), $"the Binary-prefix statement's item reads {Py.Repr(second)}, expected {Py.Repr(want)}");
    }
}
