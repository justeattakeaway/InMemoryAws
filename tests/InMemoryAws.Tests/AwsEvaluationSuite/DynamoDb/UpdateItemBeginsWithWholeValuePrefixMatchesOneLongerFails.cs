// Translated from behavioral/dynamodb/check_update_item_begins_with_whole_value_prefix_matches_one_longer_fails.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-whole-value-prefix-matches-one-longer-fails</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithWholeValuePrefixMatchesOneLongerFails
{
    private const string Check = "update-item-begins-with-whole-value-prefix-matches-one-longer-fails";

    /// <summary>
    /// begins_with is true when the prefix is the whole String value and false for that value plus
    /// one more character, so only the first update applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-whole-value-prefix-matches-one-longer-fails")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwfull-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("part-77")));
        const string sku = "KX-204";
        await ddb.PutItemAsync(table, Item(("pk", S("part-77")), ("sku", S(sku)), ("hold", N("0"))));

        Task<UpdateItemResponse> HoldIf(string prefix) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #h = #h + :one",
            ConditionExpression = "begins_with(#s, :pre)",
            ExpressionAttributeNames = Names(("#h", "hold"), ("#s", "sku")),
            ExpressionAttributeValues = Item((":one", N("1")), (":pre", S(prefix))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<string> Hold() => (await ddb.ConsistentItem(table, key))!["hold"].N;

        var applied = await HoldIf(sku);
        Ensure(
            Py.Equal(applied.Attributes, Item(("hold", N("1")))),
            $"begins_with(sku, {Py.Repr(sku)}) with the whole value returned {Py.Repr(applied.Attributes)}");
        var hold = await Hold();
        Ensure(hold == "1", $"after the whole-value prefix hold reads {Py.Repr(hold)}, expected '1'");

        var longer = sku + "0";
        var got = await RefusedWith(() => HoldIf(longer), answer => $"the call was expected to be refused but returned {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"begins_with(sku, {Py.Repr(longer)}), one character past the value, answered {Py.Repr(got)}");
        hold = await Hold();
        Ensure(hold == "1", $"the refused update moved hold to {Py.Repr(hold)}, expected '1'");
    }
}
