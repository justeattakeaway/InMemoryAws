// Translated from behavioral/dynamodb/check_update_item_condition_contains_on_number_attribute_fails_the_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-on-number-attribute-fails-the-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsOnNumberAttributeFailsTheWrite
{
    private const string Check = "update-item-condition-contains-on-number-attribute-fails-the-write";

    /// <summary>
    /// contains() over a Number attribute or an absent one never holds, not even for the equal
    /// number, so UpdateItem fails its condition and the item stays put; an NS member matches.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-on-number-attribute-fails-the-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-numcontains-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("pk", S("order-17")));
        var put = Item(("pk", S("order-17")), ("qty", N("1234")), ("lots", NS("1234", "7")), ("rev", N("0")));
        await ddb.PutItemAsync(table, put);
        var stored = WithSortedSets(put)!;

        Task<UpdateItemResponse> Bump(string path, AttributeValue operand) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET rev = rev + :one",
            ConditionExpression = "contains(#p, :probe)",
            ExpressionAttributeNames = Names(("#p", path)),
            ExpressionAttributeValues = Item((":one", N("1")), (":probe", operand)),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        });

        async Task<Dictionary<string, AttributeValue>?> Read() => WithSortedSets(await ddb.ConsistentItem(table, key));

        (string Label, string Path, AttributeValue Operand)[] cases =
        [
            ("a digit run", "qty", N("23")),
            ("the equal number", "qty", N("1234")),
            ("a digit string", "qty", S("23")),
            ("an absent attribute", "weight", N("1234")),
        ];
        foreach (var (label, path, operand) in cases)
        {
            var exc = await Refusal(
                () => Bump(path, operand),
                answer => $"the conditional update was applied, response {answer}");
            var (code, message) = exc.CodeAndMessage();
            var old = exc.OldItem() ?? [];
            Ensure(
                Py.Equal((code, message), ConditionFailed),
                $"contains({path}, {label}) answered {Py.Repr(code)} / {Py.Repr(message)}");
            Ensure(Py.Equal(WithSortedSets(old), stored), $"the failed condition on {label} returned old item {Py.Repr(old)}");
            var current = await Read();
            Ensure(Py.Equal(current, stored), $"the failed condition on {label} still changed the item to {Py.Repr(current)}");
        }

        var applied = await Bump("lots", N("1234"));
        Ensure(
            applied.Attributes is not { Count: > 0 },
            $"ReturnValues NONE still returned attributes {Py.Repr(applied.Attributes)}");
        var after = await Read();
        var expected = new Dictionary<string, AttributeValue>(stored, StringComparer.Ordinal) { ["rev"] = N("1") };
        Ensure(
            Py.Equal(after, expected),
            $"contains(lots, 1234) on an NS holding 1234 left the item as {Py.Repr(after)}");
    }
}
