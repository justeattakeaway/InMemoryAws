// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_on_present_binary_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-on-present-binary-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsOnPresentBinaryAttributeRejected
{
    private const string Check = "update-item-attribute-not-exists-on-present-binary-attribute-rejected";

    private static readonly byte[] Payload = [0x00, 0xFF, 0x10, 0x80, 0x7F];

    /// <summary>
    /// attribute_not_exists on a stored Binary attribute is false, so UpdateItem is refused and
    /// hands back the old bytes; once the attribute is removed the identical update is applied.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-on-present-binary-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-binne-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("id", S("blob-holder")));
        await ddb.PutItemAsync(table, Item(("id", S("blob-holder")), ("payload", B(Payload))));

        Task<UpdateItemResponse> GuardedUpdate() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET stamped = :s",
            ConditionExpression = "attribute_not_exists(#p)",
            ExpressionAttributeNames = Names(("#p", "payload")),
            ExpressionAttributeValues = Item((":s", S("first-writer"))),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            ReturnValues = ReturnValue.ALL_NEW,
        });

        var err = await Refusal(GuardedUpdate, answer => $"expected a refusal, the call returned {answer}");
        var got = err.CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_not_exists on a present Binary attribute answered {Py.Repr(got)}");
        var old = err.OldItem();
        Ensure(
            Py.Equal(old, Item(("id", S("blob-holder")), ("payload", B(Payload)))),
            $"the refusal's ALL_OLD item was {Py.Repr(old)}, expected the stored binary item");
        var held = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(held, Item(("id", S("blob-holder")), ("payload", B(Payload)))),
            $"after the refused update the item read back as {Py.Repr(held)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE payload" });
        var applied = (await GuardedUpdate()).Attributes;
        Ensure(
            Py.Equal(applied, Item(("id", S("blob-holder")), ("stamped", S("first-writer")))),
            $"with the Binary attribute removed the same update returned {Py.Repr(applied)}");
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Item(("id", S("blob-holder")), ("stamped", S("first-writer")))),
            $"after the accepted update the item read back as {Py.Repr(final)}");
    }
}
