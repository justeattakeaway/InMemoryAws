// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_accepts_stored_number_operand.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-accepts-stored-number-operand</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsAcceptsStoredNumberOperand
{
    private const string Check = "update-item-attribute-not-exists-accepts-stored-number-operand";

    /// <summary>
    /// UpdateItem accepts attribute_not_exists on a path holding a Number: a stored zero still
    /// exists, so the condition fails with the old item returned, and an item lacking it is updated.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-accepts-stored-number-operand")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-anen-");
        await ddb.CreateKeyedTable(table, "job", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var counted = Item(("job", S("nightly-export")), ("attempts", N("0")));
        var fresh = Item(("job", S("weekly-rollup")));
        await ddb.PutItemAsync(table, counted);
        await ddb.PutItemAsync(table, fresh);

        Task<UpdateItemResponse> Claim(string job) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("job", S(job))),
            UpdateExpression = "SET #a = :first",
            ConditionExpression = "attribute_not_exists(#a)",
            ExpressionAttributeNames = Names(("#a", "attempts")),
            ExpressionAttributeValues = Item((":first", N("1"))),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            ReturnValues = ReturnValue.ALL_NEW,
        });

        var err = await Refusal(
            () => Claim("nightly-export"),
            answer => $"the conditional update was expected to fail but returned {answer}");
        var got = err.CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_not_exists on a stored Number 0 answered {Py.Repr(got)}");
        Ensure(
            Py.Equal(err.OldItem(), counted),
            $"the failed condition returned old item {Py.Repr(err.OldItem())}, expected {Py.Repr(counted)}");
        var kept = await ddb.ConsistentItem(table, Item(("job", counted["job"])));
        Ensure(Py.Equal(kept, counted), $"the item changed to {Py.Repr(kept)} although its condition failed");

        // The neighbour: the identical request against an item without the attribute succeeds.
        var output = await Claim("weekly-rollup");
        var expected = Item(("job", S("weekly-rollup")), ("attempts", N("1")));
        Ensure(
            Py.Equal(output.Attributes, expected),
            $"the update on an item lacking the attribute returned {Py.Repr(output.Attributes)}");
        var stored = await ddb.ConsistentItem(table, Item(("job", fresh["job"])));
        Ensure(
            Py.Equal(stored, expected),
            $"after the accepted update the item reads {Py.Repr(stored)}, expected attempts N 1");
    }
}
