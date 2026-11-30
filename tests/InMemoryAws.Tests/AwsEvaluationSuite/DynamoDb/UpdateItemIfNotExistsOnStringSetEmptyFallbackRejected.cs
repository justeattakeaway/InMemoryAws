// Translated from behavioral/dynamodb/check_update_item_if_not_exists_on_string_set_empty_fallback_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-if-not-exists-on-string-set-empty-fallback-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIfNotExistsOnStringSetEmptyFallbackRejected
{
    private const string Check = "update-item-if-not-exists-on-string-set-empty-fallback-rejected";

    /// <summary>
    /// if_not_exists on a stored String Set evaluates to that set and seeds an absent one, but an
    /// empty-set fallback is refused even though the stored set makes it unused, and nothing changes.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-if-not-exists-on-string-set-empty-fallback-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ine-ss-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        await ddb.PutItemAsync(table, Item(("pk", S("tagged")), ("labels", SS("red", "blue")), ("rev", N("0"))));

        // Legal neighbour: a non-empty fallback, where the stored set wins and the absent one is seeded.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("tagged"))),
            UpdateExpression =
                "SET labels = if_not_exists(labels, :fb), spare = if_not_exists(spare, :fb), " +
                "rev = rev + :one",
            ExpressionAttributeValues = Item((":fb", SS("green")), (":one", N("1"))),
        });
        var item = await Labels(ddb, table);
        var labels = item.GetValueOrDefault("labels");
        Ensure(
            labels?.SS is not null && Py.Equal(Sorted(labels.SS), Sorted(["red", "blue"])),
            $"if_not_exists must keep the stored String Set {{red, blue}}, item became {Py.Repr(item)}");
        Ensure(
            Py.Equal(item.GetValueOrDefault("spare"), SS("green")),
            $"if_not_exists on an absent attribute must store the fallback set {{green}}, got {Py.Repr(item)}");
        Ensure(Py.Equal(item.GetValueOrDefault("rev"), N("1")), $"the accepted update must bump rev to 1, got {Py.Repr(item)}");

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = Item(("pk", S("tagged"))),
                UpdateExpression = "SET labels = if_not_exists(labels, :empty), rev = rev + :one",
                ExpressionAttributeValues = Item((":empty", SS()), (":one", N("1"))),
            }),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, (
                "ValidationException",
                "1 validation error detected: One or more parameter values were invalid: " +
                "An string set  may not be empty")),
            $"an empty String Set fallback must be refused with its validation message, got {Py.Repr(got)}");

        var after = await Labels(ddb, table);
        Ensure(
            Py.Equal(after, item),
            $"the refused update must leave the item exactly as before, {Py.Repr(item)} became {Py.Repr(after)}");
    }

    /// <summary>The check's <c>_labels</c>: the item under <c>tagged</c>, which must be there.</summary>
    private static async Task<Dictionary<string, AttributeValue>> Labels(IAmazonDynamoDB ddb, string table)
    {
        var got = await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Item(("pk", S("tagged"))), ConsistentRead = true });
        Ensure(got.Item is { Count: > 0 }, $"GetItem found no item under the written key: {Py.Repr(got.Item)}");
        return got.Item;
    }
}
