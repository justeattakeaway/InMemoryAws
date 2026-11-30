// Translated from behavioral/dynamodb/check_update_delete_from_binary_scalar_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-delete-from-binary-scalar-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateDeleteFromBinaryScalarAttributeRejected
{
    private const string Check = "update-delete-from-binary-scalar-attribute-rejected";

    private const string ScalarOperand =
        "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
        "operator or function; operator: DELETE, operand type: Binary, " +
        "typeSet: ALLOWED_FOR_DELETE_OPERAND";

    /// <summary>
    /// DELETE of a binary set from a stored Binary scalar is refused and leaves the item intact,
    /// while the same DELETE on a stored binary set removes exactly the listed members.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-delete-from-binary-scalar-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-delbin-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table still {Py.Repr(status)} at the deadline");

        var key = Item(("id", S("blob-3")));
        var original = Item(
            ("id", S("blob-3")),
            ("digest", B([0x0a, 0x0b])),
            ("chunks", BS([0x0a], [0x0b], [0x0c])));
        await ddb.PutItemAsync(table, original);

        async Task<(string? Code, string? Message)> Refused(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();

        var got = await Refused(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE digest :drop",
            ExpressionAttributeValues = Item((":drop", BS([0x0a]))),
        }));
        Ensure(
            Py.Equal(got, ("ValidationException", IncorrectOperandType)),
            $"DELETE of a binary set from a stored Binary scalar gave {Py.Repr(got)}");
        got = await Refused(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE chunks :drop",
            ExpressionAttributeValues = Item((":drop", B([0x0a]))),
        }));
        Ensure(
            Py.Equal(got, ("ValidationException", ScalarOperand)),
            $"DELETE with a Binary scalar operand on a stored binary set gave {Py.Repr(got)}");

        var stored = await ddb.ConsistentItem(table, key) ?? [];
        var rest = stored.Where(e => e.Key != "chunks").ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
        Ensure(
            Py.Equal(rest, Item(("id", S("blob-3")), ("digest", original["digest"]))),
            $"the refused DELETE changed the item to {Py.Repr(stored)}");
        Ensure(
            Py.Equal(SortedBytes(stored.GetValueOrDefault("chunks")?.BS), new byte[][] { [0x0a], [0x0b], [0x0c] }),
            $"the refused DELETE changed the binary set to {Py.Repr(stored.GetValueOrDefault("chunks"))}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE chunks :drop",
            ExpressionAttributeValues = Item((":drop", BS([0x0a], [0x0c]))),
        });
        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(after["chunks"], BS([0x0b])), $"DELETE on the stored binary set left {Py.Repr(after["chunks"])}");
        Ensure(
            Py.Equal(after["digest"], original["digest"]),
            $"the Binary scalar changed to {Py.Repr(after["digest"])} though no update touched it");
    }
}
