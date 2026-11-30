// Translated from behavioral/dynamodb/check_update_item_set_nested_path_through_string_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-nested-path-through-string-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetNestedPathThroughStringSetRejected
{
    private const string Check = "update-item-set-nested-path-through-string-set-rejected";

    private const string InvalidPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// A SET whose path steps into a String Set as if it were a map is refused and the set is
    /// left as it was, while the same nested SET into a map attribute of the same item applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-nested-path-through-string-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ss-nest-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("id", S("colours")));
        await ddb.PutItemAsync(table, Item(("id", S("colours")), ("palette", SS("teal", "amber")), ("detail", M())));

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET detail.shade = :v",
            ExpressionAttributeValues = Item((":v", S("dark"))),
        });
        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["detail"], M(("shade", S("dark")))),
            $"SET detail.shade into a map left detail as {Py.Repr(item["detail"])}");

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET palette.shade = :v",
                ExpressionAttributeValues = Item((":v", S("light"))),
            }),
            answer => $"the update was accepted, answering {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", InvalidPath)),
            $"SET palette.shade with palette a String Set answered {Py.Repr(got)}, expected " +
            $"{Py.Repr(("ValidationException", InvalidPath))}");

        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(after["palette"].SS), Sorted(["teal", "amber"])),
            $"the refused update changed palette to {Py.Repr(after["palette"])}");
        Ensure(
            Py.Equal(after["detail"], M(("shade", S("dark")))),
            $"the refused update changed detail to {Py.Repr(after["detail"])}");
        Ensure(
            Py.Equal(Sorted(after.Keys), new List<string> { "detail", "id", "palette" }),
            $"the refused update left attributes {Py.Repr(Sorted(after.Keys))}");
    }
}
