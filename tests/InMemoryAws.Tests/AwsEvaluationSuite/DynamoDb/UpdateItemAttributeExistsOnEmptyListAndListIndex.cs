// Translated from behavioral/dynamodb/check_update_item_attribute_exists_on_empty_list_and_list_index.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-on-empty-list-and-list-index</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsOnEmptyListAndListIndex
{
    private const string Check = "update-item-attribute-exists-on-empty-list-and-list-index";

    /// <summary>
    /// attribute_exists is true for an empty List, so a guarded list_append applies; on a list
    /// element path it is true for an index that holds a value and false one past the end.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-on-empty-list-and-list-index")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-lexist-");
        await ddb.CreateKeyedTable(table, "queue", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("queue", S("inbox")));
        await ddb.PutItemAsync(table, Item(("queue", S("inbox")), ("jobs", L())));

        var appended = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #j = list_append(#j, :more)",
            ConditionExpression = "attribute_exists(#j)",
            ExpressionAttributeNames = Names(("#j", "jobs")),
            ExpressionAttributeValues = Item((":more", L(S("job-1")))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(appended, Item(("jobs", L(S("job-1"))))),
            $"guarded list_append on an empty List returned {Py.Repr(appended)}");

        Task<UpdateItemResponse> Mark(int index) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET marked = :m",
            ConditionExpression = $"attribute_exists(#j[{index}])",
            ExpressionAttributeNames = Names(("#j", "jobs")),
            ExpressionAttributeValues = Item((":m", N(index.ToString(CultureInfo.InvariantCulture)))),
        });

        var pastEnd = (await Refusal(
            () => Mark(1),
            answer => $"expected a refusal, the call returned {answer}")).CodeAndMessage();
        Ensure(Py.Equal(pastEnd, ConditionFailed), $"attribute_exists on the index past the list's end answered {Py.Repr(pastEnd)}");
        var unmarked = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(unmarked, Item(("queue", S("inbox")), ("jobs", L(S("job-1"))))),
            $"after the refused index guard the item read back as {Py.Repr(unmarked)}");

        await Mark(0);
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Item(("queue", S("inbox")), ("jobs", L(S("job-1"))), ("marked", N("0")))),
            $"after the index-0 guard held the item read back as {Py.Repr(final)}");
    }
}
