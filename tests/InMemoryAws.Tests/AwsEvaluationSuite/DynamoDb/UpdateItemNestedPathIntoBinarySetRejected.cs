// Translated from behavioral/dynamodb/check_update_item_nested_path_into_binary_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-nested-path-into-binary-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemNestedPathIntoBinarySetRejected
{
    private const string Check = "update-item-nested-path-into-binary-set-rejected";

    private const string BadPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// A Binary Set has no addressable members: an update path indexing into it or naming a key
    /// under it is refused and the set is left as stored, while the same index on a List works.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-nested-path-into-binary-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bspath-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        var allowed = Math.Max(20.0, Math.Min(240.0, ctx.TimeLeftSeconds - 45.0));
        await ddb.UntilActive(table, allowed, status => $"table stayed {Py.Repr(status)} for {allowed:F0}s, never ACTIVE");

        var key = Item(("pk", S("set-holder")));
        await ddb.PutItemAsync(table, Item(
            ("pk", S("set-holder")),
            ("chunks", BS([0x0a], [0x0b])),
            ("frames", L(B([0x0a]), B([0x0b])))));
        var piece = Item((":piece", B([0x0c])));

        foreach (var (expression, names) in new (string, Dictionary<string, string>?)[]
        {
            ("SET chunks[0] = :piece", null),
            ("SET chunks.#part = :piece", Names(("#part", "part"))),
        })
        {
            var (code, message) = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = expression,
                    ExpressionAttributeValues = piece,
                    ExpressionAttributeNames = names,
                }),
                answer => $"the call was expected to fail but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal((code, message), ("ValidationException", BadPath)),
                $"{Py.Repr(expression)} on a BS attribute answered {Py.Repr(code)} {Py.Repr(message)}, " +
                $"expected ValidationException {Py.Repr(BadPath)}");
        }

        var untouched = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(SortedBytes(untouched["chunks"].BS), SortedBytes(new byte[][] { [0x0a], [0x0b] })),
            $"a refused path must leave the Binary Set as stored; it reads {Py.Repr(untouched["chunks"])}");

        var listed = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET frames[0] = :piece",
            ExpressionAttributeValues = piece,
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(listed.Attributes, Item(("frames", L(B([0x0c]))))),
            "SET frames[0] on a List should replace its first element; UPDATED_NEW was " +
            $"{Py.Repr(listed.Attributes)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD chunks :more",
            ExpressionAttributeValues = Item((":more", BS([0x0c]))),
        });
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(SortedBytes(final["chunks"].BS), SortedBytes(new byte[][] { [0x0a], [0x0b], [0x0c] })),
            $"ADD on the whole Binary Set should union the new member; it reads {Py.Repr(final["chunks"])}");
        Ensure(
            Py.Equal(final["frames"], L(B([0x0c]), B([0x0b]))),
            "the List should hold the replaced first element and the original second; " +
            $"it reads {Py.Repr(final["frames"])}");
    }
}
