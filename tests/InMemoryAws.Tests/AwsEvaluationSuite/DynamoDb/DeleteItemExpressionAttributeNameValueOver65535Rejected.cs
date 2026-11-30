// Translated from behavioral/dynamodb/check_delete_item_expression_attribute_name_value_over_65535_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-expression-attribute-name-value-over-65535-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemExpressionAttributeNameValueOver65535Rejected
{
    private const string Check = "delete-item-expression-attribute-name-value-over-65535-rejected";

    /// <summary>
    /// DeleteItem refuses an expression attribute name 65536 characters long and keeps the item,
    /// while a 65535-character name in the same condition is accepted and the item is deleted.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-item-expression-attribute-name-value-over-65535-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-eanlen-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 100));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("doc", S("draft-7")));
        await ddb.PutItemAsync(table, Item(("doc", S("draft-7")), ("state", S("open"))));

        Task<DeleteItemResponse> DeleteWith(string name) => ddb.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = table,
            Key = key,
            ConditionExpression = "attribute_not_exists(#absent)",
            ExpressionAttributeNames = Names(("#absent", name)),
        });

        var got = (await Refusal(() => DeleteWith(new string('q', 65536)), answer => $"DeleteItem was expected to be refused but was accepted: {answer}")).CodeAndMessage();
        var message = got.Message ?? "";
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Attribute name is too large, must be less than 65536 bytes " +
                "for key #absent"),
            $"a 65536-character expression attribute name gave {Py.Repr(got.Code)} {Py.Repr(message[..Math.Min(300, message.Length)])}");

        var kept = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(kept, Item(("doc", S("draft-7")), ("state", S("open")))), $"the refused delete changed the item: {Py.Repr(kept)}");

        await DeleteWith(new string('q', 65535));
        var gone = await ddb.ConsistentItem(table, key);
        Ensure(gone is null, $"the accepted delete left the item: {Py.Repr(gone)}");
    }
}
