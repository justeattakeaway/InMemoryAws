// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_on_binary_set_rejected_until_emptied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-on-binary-set-rejected-until-emptied</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsOnBinarySetRejectedUntilEmptied
{
    private const string Check = "update-item-attribute-not-exists-on-binary-set-rejected-until-emptied";

    /// <summary>
    /// attribute_not_exists on a held binary-set attribute is false and refuses UpdateItem; a DELETE
    /// of every element removes the attribute, after which the identical conditional update applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-on-binary-set-rejected-until-emptied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tableName = FidelityContext.UniqueName("sim2real-bsnotex-");
        await ddb.CreateKeyedTable(tableName, "upload", Check);
        ctx.OnCleanup(DropTable(ddb, tableName, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(tableName, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("upload", S("multipart-3")));
        byte[][] parts = [[0x00, 0x10], [0x20, 0x30, 0x40]];
        await ddb.PutItemAsync(tableName, Item(("upload", S("multipart-3")), ("pending", BS(parts))));

        Task<UpdateItemResponse> Finalize() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tableName,
            Key = key,
            UpdateExpression = "SET #done = :yes",
            ConditionExpression = "attribute_not_exists(#p)",
            ExpressionAttributeNames = Names(("#done", "complete"), ("#p", "pending")),
            ExpressionAttributeValues = Item((":yes", S("sealed"))),
        });

        var exc = await Refusal(Finalize, answer => $"a conditional update meant to be refused went through: {answer}");
        var got = exc.CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"attribute_not_exists(pending) with pending a present binary set answered {Py.Repr(got)}");
        var held = (await ddb.ConsistentItem(tableName, key))!;
        Ensure(!held.ContainsKey("complete"), $"the refused update still wrote complete: {Py.Repr(held)}");
        Ensure(
            Py.Equal(SortedBytes(held["pending"].BS), SortedBytes(parts)),
            $"pending changed to {Py.Repr(held["pending"])}");

        var emptied = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tableName,
            Key = key,
            UpdateExpression = "DELETE #p :all",
            ExpressionAttributeNames = Names(("#p", "pending")),
            ExpressionAttributeValues = Item((":all", BS(parts))),
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        Ensure(
            !emptied.ContainsKey("pending"),
            $"deleting every element of the binary set left the attribute in place: {Py.Repr(emptied)}");

        await Finalize();
        var final = await ddb.ConsistentItem(tableName, key);
        Ensure(
            Py.Equal(final, Item(("upload", S("multipart-3")), ("complete", S("sealed")))),
            $"once pending was emptied the conditional update should apply; item is {Py.Repr(final)}");
    }
}
