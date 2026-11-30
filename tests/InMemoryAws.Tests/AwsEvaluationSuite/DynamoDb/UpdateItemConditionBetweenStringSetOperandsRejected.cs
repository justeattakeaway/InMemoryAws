// Translated from behavioral/dynamodb/check_update_item_condition_between_string_set_operands_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-between-string-set-operands-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBetweenStringSetOperandsRejected
{
    private const string Check = "update-item-condition-between-string-set-operands-rejected";

    private const string SetBoundsMessage =
        "1 validation error detected: Invalid ConditionExpression: " +
        "Incorrect operand type for operator or function; " +
        "operator or function: BETWEEN, operand type: SS";

    /// <summary>
    /// An UpdateItem condition using BETWEEN with string-set bounds is refused before any write,
    /// while the same range over string bounds is evaluated, against a string and a stored set alike.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-between-string-set-operands-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-btwss-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("range-item")));
        await ddb.PutItemAsync(
            table,
            Item(("pk", S("range-item")), ("grade", S("m")), ("labels", SS("k", "q")), ("hits", N("0"))));

        async Task<Dictionary<string, AttributeValue>> Stored() => await ddb.ConsistentItem(table, key) ?? [];

        async Task<(string? Code, string? Message)> Refused(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();

        // Legal neighbour: the same BETWEEN over string bounds on a string attribute holds and writes.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = :one",
            ConditionExpression = "grade BETWEEN :lo AND :hi",
            ExpressionAttributeValues = Item((":one", N("1")), (":lo", S("a")), (":hi", S("z"))),
        });
        var afterControl = await Stored();
        Ensure(
            Py.Equal(afterControl.GetValueOrDefault("hits"), N("1")),
            "BETWEEN 'a' AND 'z' on grade 'm' should have allowed the write; hits is " +
            $"{Py.Repr(afterControl.GetValueOrDefault("hits"))}");

        var got = await Refused(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = :two",
            ConditionExpression = "labels BETWEEN :lo AND :hi",
            ExpressionAttributeValues = Item((":two", N("2")), (":lo", SS("a")), (":hi", SS("z"))),
        }));
        Ensure(
            Py.Equal(got, ("ValidationException", SetBoundsMessage)),
            "BETWEEN with string-set bounds: expected ValidationException " +
            $"{Py.Repr(SetBoundsMessage)}, got {Py.Repr(got)}");

        // A stored string set against string bounds is a type mismatch at evaluation: the condition
        // is false rather than malformed.
        got = await Refused(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = :three",
            ConditionExpression = "labels BETWEEN :lo AND :hi",
            ExpressionAttributeValues = Item((":three", N("3")), (":lo", S("a")), (":hi", S("z"))),
        }));
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"BETWEEN on a stored string set with string bounds: got {Py.Repr(got)}");

        var final = await Stored();
        Ensure(
            Py.Equal(final.GetValueOrDefault("hits"), N("1")),
            $"a refused or failed update changed hits to {Py.Repr(final.GetValueOrDefault("hits"))}; " +
            "expected the control's 1");
        Ensure(
            Py.Equal(Sorted(final.GetValueOrDefault("labels")?.SS), new List<string> { "k", "q" }),
            $"the stored string set changed: {Py.Repr(final.GetValueOrDefault("labels"))}");
    }
}
