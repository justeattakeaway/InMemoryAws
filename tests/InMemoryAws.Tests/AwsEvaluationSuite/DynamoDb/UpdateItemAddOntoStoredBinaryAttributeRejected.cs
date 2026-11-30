// Translated from behavioral/dynamodb/check_update_item_add_onto_stored_binary_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-add-onto-stored-binary-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAddOntoStoredBinaryAttributeRejected
{
    private const string Check = "update-item-add-onto-stored-binary-attribute-rejected";

    private static readonly (string, string) WrongType = ("ValidationException", IncorrectOperandType);

    /// <summary>
    /// ADD onto a stored Binary scalar is refused as a wrong-type operand, whether the value is a
    /// Number or a Binary Set, and applies no other action; ADD onto a stored Binary Set merges.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-add-onto-stored-binary-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-addbin-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("blob-holder")));
        var stored = Item(("pk", S("blob-holder")), ("payload", B([0x0a, 0x0b, 0x0c])), ("chunks", BS([0x01])));
        await ddb.PutItemAsync(table, stored);

        async Task<Dictionary<string, AttributeValue>> Read() => await ddb.ConsistentItem(table, key) ?? [];

        Func<Task<UpdateItemResponse>> Update(string expr, Dictionary<string, AttributeValue> values) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = expr,
            ExpressionAttributeValues = values,
            ReturnValues = ReturnValue.ALL_NEW,
        });

        async Task<(string? Code, string? Message)> Refused(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();

        var got = await Refused(Update("ADD payload :n", Item((":n", N("1")))));
        Ensure(Py.Equal(got, WrongType), $"ADD of a Number onto a stored B attribute answered {Py.Repr(got)}");
        got = await Refused(Update("ADD payload :more", Item((":more", BS([0x02])))));
        Ensure(Py.Equal(got, WrongType), $"ADD of a Binary Set onto a stored B attribute answered {Py.Repr(got)}");
        got = await Refused(Update("SET note = :s ADD payload :more", Item((":s", S("written")), (":more", BS([0x02])))));
        Ensure(Py.Equal(got, WrongType), $"SET plus ADD onto a stored B attribute answered {Py.Repr(got)}");
        var item = await Read();
        Ensure(Py.Equal(item, stored), $"refused ADD updates changed the item to {Py.Repr(item)}");

        // Legal neighbour: the same ADD onto a stored Binary Set merges the element in.
        var output = await Update("ADD chunks :more", Item((":more", BS([0x02]))))();
        Ensure(
            Py.Equal(SortedBytes(output.Attributes["chunks"].BS), new byte[][] { [0x01], [0x02] }),
            $"ADD onto a stored BS returned {Py.Repr(output.Attributes)}");
        item = await Read();
        Ensure(Py.Equal(SortedBytes(item["chunks"].BS), new byte[][] { [0x01], [0x02] }), $"merged BS read back as {Py.Repr(item)}");
        Ensure(Py.Equal(item["payload"], B([0x0a, 0x0b, 0x0c])), $"payload changed to {Py.Repr(item["payload"])}");
        Ensure(!item.ContainsKey("note"), $"the refused SET left note={Py.Repr(item.GetValueOrDefault("note"))}");
    }
}
