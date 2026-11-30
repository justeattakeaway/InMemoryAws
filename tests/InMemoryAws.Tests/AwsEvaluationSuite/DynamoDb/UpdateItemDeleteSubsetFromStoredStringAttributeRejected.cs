// Translated from behavioral/dynamodb/check_update_item_delete_subset_from_stored_string_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-delete-subset-from-stored-string-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemDeleteSubsetFromStoredStringAttributeRejected
{
    private const string Check = "update-item-delete-subset-from-stored-string-attribute-rejected";

    private static readonly (string, string) TypeRefusal = ("ValidationException", IncorrectOperandType);

    /// <summary>
    /// DELETE path :subset is refused when the stored attribute is a String, even one equal to the
    /// subset's member, while the same subset deletes from a String Set; the String stays intact.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-delete-subset-from-stored-string-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-delstr-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("shelf")));
        await ddb.PutItemAsync(table, Item(("id", S("shelf")), ("colour", S("teal")), ("palette", SS("teal", "amber", "plum"))));
        var subset = Item((":drop", SS("teal")));

        async Task<Dictionary<string, AttributeValue>> Read() => (await ddb.ConsistentItem(table, key))!;

        async Task<(string? Code, string? Message)> Refused(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(
                call,
                answer => $"the DELETE action was expected to be refused but returned {answer}")).CodeAndMessage();

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE palette :drop",
            ExpressionAttributeValues = subset,
        });
        var palette = Sorted((await Read())["palette"].SS);
        Ensure(Py.Equal(palette, new[] { "amber", "plum" }), $"DELETE palette ['teal'] left the String Set as {Py.Repr(palette)}");

        var got = await Refused(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE colour :drop",
            ExpressionAttributeValues = subset,
        }));
        Ensure(Py.Equal(got, TypeRefusal), $"DELETE from a stored String gave {Py.Repr(got)}, expected {Py.Repr(TypeRefusal)}");
        var item = await Read();
        var colour = item.GetValueOrDefault("colour");
        Ensure(Py.Equal(colour, S("teal")), $"the refused DELETE left colour as {Py.Repr(colour)}");
        Ensure(
            Py.Equal(Sorted(item["palette"].SS), new[] { "amber", "plum" }),
            $"the refused DELETE changed palette to {Py.Repr(item["palette"])}");

        var gotCombined = await Refused(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET touched = :t DELETE colour :drop",
            ExpressionAttributeValues = Item((":drop", SS("teal")), (":t", Bool(true))),
        }));
        Ensure(
            Py.Equal(gotCombined, TypeRefusal),
            $"SET plus DELETE from a stored String gave {Py.Repr(gotCombined)}, expected {Py.Repr(TypeRefusal)}");
        var after = await Read();
        Ensure(
            !after.ContainsKey("touched"),
            $"the refused update still applied its SET action: {Py.Repr(after.GetValueOrDefault("touched"))}");
    }
}
