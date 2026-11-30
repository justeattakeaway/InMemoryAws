// Translated from behavioral/dynamodb/check_update_condition_between_binary_set_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-condition-between-binary-set-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateConditionBetweenBinarySetBoundsRejected
{
    private const string Check = "update-condition-between-binary-set-bounds-rejected";

    private const string BsRefusal =
        "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for operator or function; " +
        "operator or function: BETWEEN, operand type: BS";

    /// <summary>
    /// UpdateItem refuses BETWEEN whose bounds are binary sets and writes nothing, while binary
    /// bounds are accepted: they apply the update on a B attribute and fail the condition on a BS one.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-condition-between-binary-set-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-btwbs-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("row-1")));
        var seed = Item(
            ("id", S("row-1")),
            ("token_b", B([0x10])),
            ("tokens_bs", BS([0x01], [0x7f])),
            ("state", S("initial")));
        await ddb.PutItemAsync(table, seed);
        seed = WithSortedSets(seed)!;

        async Task<Dictionary<string, AttributeValue>?> Stored() => WithSortedSets(await ddb.ConsistentItem(table, key));

        UpdateItemRequest SetState(string condition, Dictionary<string, AttributeValue> values) => new()
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #st = :next",
            ConditionExpression = condition,
            ExpressionAttributeNames = Names(("#st", "state")),
            ExpressionAttributeValues = values,
        };

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(SetState(
                "tokens_bs BETWEEN :lo AND :hi",
                Item((":lo", BS([0x00])), (":hi", BS([0xff])), (":next", S("via-set-bounds"))))),
            answer => $"the update was expected to be refused but was applied: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", BsRefusal)),
            $"BETWEEN with BS bounds answered {Py.Repr(code)}: {Py.Repr(message)}; expected {Py.Repr(BsRefusal)}");
        var afterRefusal = await Stored();
        Ensure(
            Py.Equal(afterRefusal, seed),
            $"the refused update changed the item to {Py.Repr(afterRefusal)}; expected {Py.Repr(seed)}");

        (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(SetState(
                "tokens_bs BETWEEN :lo AND :hi",
                Item((":lo", B([0x00])), (":hi", B([0xff])), (":next", S("via-set-attribute"))))),
            answer => $"the update was expected to be refused but was applied: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ConditionFailed),
            $"B bounds against a BS attribute answered {Py.Repr(code)}: {Py.Repr(message)}; expected the " +
            "condition to evaluate false");
        Ensure(Py.Equal(await Stored(), seed), "a failed condition still modified the item");

        var request = SetState(
            "token_b BETWEEN :lo AND :hi",
            Item((":lo", B([0x00])), (":hi", B([0xff])), (":next", S("via-byte-bounds"))));
        request.ReturnValues = ReturnValue.UPDATED_NEW;
        var applied = await ddb.UpdateItemAsync(request);
        Ensure(
            Py.Equal(applied.Attributes, Item(("state", S("via-byte-bounds")))),
            $"B bounds on a B attribute returned {Py.Repr(applied.Attributes)}");
        var final = await Stored();
        var expected = new Dictionary<string, AttributeValue>(seed) { ["state"] = S("via-byte-bounds") };
        Ensure(
            Py.Equal(final, expected),
            $"item after the accepted update is {Py.Repr(final)}; only state should have changed");
    }
}
