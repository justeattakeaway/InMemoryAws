// Translated from behavioral/dynamodb/check_update_item_set_nested_path_through_string_scalar_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-nested-path-through-string-scalar-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetNestedPathThroughStringScalarRejected
{
    private const string Check = "update-item-set-nested-path-through-string-scalar-rejected";

    private const string BadDocPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// SET on a.b where a holds a String is refused without touching the item, and SET on the
    /// neighbouring path c.b where c holds a map writes the nested key under the same placeholders.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-nested-path-through-string-scalar-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-s-nest-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("pk", S("order-7")));
        await ddb.PutItemAsync(table, Item(
            ("pk", S("order-7")), ("label", S("fragile")), ("ship", M(("zone", N("3"))))));

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #a.#k = :v",
                ExpressionAttributeNames = Names(("#a", "label"), ("#k", "carrier")),
                ExpressionAttributeValues = Item((":v", S("rail"))),
            }),
            answer => $"expected a refusal, the call returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", BadDocPath)),
            $"SET label.carrier with label a String answered {Py.Repr(got)}, expected " +
            $"{Py.Repr(("ValidationException", BadDocPath))}");

        var kept = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(kept, Item(("pk", S("order-7")), ("label", S("fragile")), ("ship", M(("zone", N("3")))))),
            $"the refused update altered the item to {Py.Repr(kept)}");

        var reply = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #a.#k = :v",
            ExpressionAttributeNames = Names(("#a", "ship"), ("#k", "carrier")),
            ExpressionAttributeValues = Item((":v", S("rail"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(reply.Attributes, Item(("ship", M(("carrier", S("rail")))))),
            $"UPDATED_NEW for SET ship.carrier was {Py.Repr(reply.Attributes)}");
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final["ship"], M(("zone", N("3")), ("carrier", S("rail")))),
            $"after SET ship.carrier the map reads {Py.Repr(final["ship"])}");
        Ensure(Py.Equal(final["label"], S("fragile")), $"label changed to {Py.Repr(final["label"])}");
    }
}
