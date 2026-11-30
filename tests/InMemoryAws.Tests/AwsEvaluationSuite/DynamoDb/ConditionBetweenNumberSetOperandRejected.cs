// Translated from behavioral/dynamodb/check_condition_between_number_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.condition-between-number-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConditionBetweenNumberSetOperandRejected
{
    private const string Check = "condition-between-number-set-operand-rejected";

    /// <summary>
    /// A Number Set bound in a ConditionExpression BETWEEN is refused before evaluation, while a
    /// stored Number Set compared against Number bounds only makes the condition false.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.condition-between-number-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-btw-ns-");
        await ddb.CreateKeyedTable(name, "sku", Check);

        // How many 2 s waiter polls the remaining check time allows, never fewer than 15.
        int Attempts() => Math.Max(15, (int)(((ctx.TimeLeftSeconds is var left and > 0 ? left : 300.0) - 30.0) / 2));

        ctx.OnCleanup(async () => await DropTable(ddb, name, waitMaxAttempts: Attempts())());
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: Attempts());

        var key = Item(("sku", S("bolt-m8")));
        await ddb.PutItemAsync(name, Item(("sku", S("bolt-m8")), ("qty", N("40")), ("sizes", NS("8", "10"))));
        Dictionary<string, AttributeValue> Numeric() => Item((":inc", N("1")), (":lo", N("5")), (":hi", N("50")));

        Task<UpdateItemResponse> Bump(string condition, Dictionary<string, AttributeValue> values) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "ADD audits :inc",
            ConditionExpression = condition,
            ExpressionAttributeValues = values,
        });

        // Legal neighbour: Number attribute between Number bounds holds, so the update applies.
        await Bump("qty BETWEEN :lo AND :hi", Numeric());

        var got = (await Refusal(
            () => Bump("qty BETWEEN :lo AND :hi", Item((":inc", N("1")), (":lo", NS("5")), (":hi", NS("50")))),
            answer => $"expected a refusal, the call succeeded with {answer}")).CodeAndMessage();
        var parseError =
            "1 validation error detected: Invalid ConditionExpression: Incorrect operand " +
            "type for operator or function; operator or function: BETWEEN, operand type: NS";
        Ensure(
            got == ("ValidationException", parseError),
            $"BETWEEN with Number Set bounds answered {Py.Repr(got)}, expected {Py.Repr(("ValidationException", parseError))}");

        got = (await Refusal(() => Bump("sizes BETWEEN :lo AND :hi", Numeric()), answer => $"expected a refusal, the call succeeded with {answer}")).CodeAndMessage();
        Ensure(
            got == ConditionFailed,
            $"BETWEEN on a stored Number Set with Number bounds answered {Py.Repr(got)}, expected the condition to evaluate false");

        var seen = (await ddb.ConsistentItem(name, key))!;
        Ensure(
            Py.Equal(seen.GetValueOrDefault("audits"), N("1")),
            $"audits is {Py.Repr(seen.GetValueOrDefault("audits"))} after one applied and two refused updates, expected {{'N': '1'}}");
        Ensure(
            Sorted(seen.GetValueOrDefault("sizes")?.NS).SequenceEqual(["10", "8"]),
            $"the stored Number Set changed to {Py.Repr(seen.GetValueOrDefault("sizes"))}, expected {{8, 10}}");

        // Restore: once the attribute is a Number in range, the identical conditional update applies.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET sizes = :n",
            ExpressionAttributeValues = Item((":n", N("10"))),
        });
        await Bump("sizes BETWEEN :lo AND :hi", Numeric());
        var final = (await ddb.ConsistentItem(name, key))!;
        Ensure(
            Py.Equal(final.GetValueOrDefault("audits"), N("2")) && Py.Equal(final.GetValueOrDefault("sizes"), N("10")),
            $"after sizes became the Number 10, read audits={Py.Repr(final.GetValueOrDefault("audits"))} " +
            $"sizes={Py.Repr(final.GetValueOrDefault("sizes"))}, expected audits 2 and sizes 10");
    }
}
