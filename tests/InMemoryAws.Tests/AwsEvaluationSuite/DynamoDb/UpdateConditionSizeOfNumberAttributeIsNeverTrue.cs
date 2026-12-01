// Translated from behavioral/dynamodb/check_update_condition_size_of_number_attribute_is_never_true.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-condition-size-of-number-attribute-is-never-true</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateConditionSizeOfNumberAttributeIsNeverTrue
{
    private const string Check = "update-condition-size-of-number-attribute-is-never-true";

    /// <summary>
    /// size() of a Number attribute is accepted but has no value: every comparison on it is
    /// false, at the digit count too, and its negation holds, while size() of a String counts.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-condition-size-of-number-attribute-is-never-true")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-sizen-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            _ => "table did not become ACTIVE");

        var key = Item(("id", S("meter")));
        await ddb.PutItemAsync(table, Item(("id", S("meter")), ("reading", N("12345")), ("label", S("12345")), ("step", N("0"))));

        Func<Task<UpdateItemResponse>> Bump(string condition, string bound, string to) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET step = :to",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":to", N(to)), (":b", N(bound))),
        });

        foreach (var (condition, bound) in new[] { ("size(reading) > :b", "0"), ("size(reading) = :b", "5"), ("size(reading) <= :b", "1000") })
        {
            var (code, message) = (await Refusal(
                Bump(condition, bound, "9"),
                answer => $"the condition was expected to be false but the update ran: {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal((code, message), ConditionFailed),
                $"{condition} with :b={bound} on a stored Number answered {Py.Repr(code)} {Py.Repr(message)}");
        }

        var unchanged = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(unchanged["step"], N("0")), $"a false condition still set step {Py.Repr(unchanged["step"])}");

        await Bump("NOT (size(reading) > :b)", "0", "1")();
        var afterNot = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(afterNot["step"], N("1")), $"NOT (size(reading) > 0) left step {Py.Repr(afterNot["step"])}");

        // Neighbour: the same digits held as a String have a size.
        await Bump("size(label) = :b", "5", "2")();
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(final["step"], N("2")), $"size(label) = 5 on a 5-character String left {Py.Repr(final["step"])}");
        Ensure(Py.Equal(final["reading"], N("12345")), $"reading changed to {Py.Repr(final["reading"])}");
    }
}
