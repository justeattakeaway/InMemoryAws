// Translated from behavioral/dynamodb/check_update_item_capped_counter_admits_exactly_the_cap_of_ten_concurrent_increments.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-capped-counter-admits-exactly-the-cap-of-ten-concurrent-increments</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemCappedCounterAdmitsExactlyTheCapOfTenConcurrentIncrements
{
    private const string Check = "update-item-capped-counter-admits-exactly-the-cap-of-ten-concurrent-increments";
    private const int Callers = 10;
    private const int Cap = 6;

    /// <summary>
    /// Ten parallel UpdateItem increments guarded by seats &lt; 6 each evaluate the item's latest
    /// state: exactly six succeed with the distinct values 1..6, every other one is refused seeing 6.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-capped-counter-admits-exactly-the-cap-of-ten-concurrent-increments")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-capctr-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("pk", S("event-42")));
        await ddb.PutItemAsync(table, Item(("pk", S("event-42")), ("seats", N("0"))));

        async Task<(string Outcome, int Won, (string? Code, string? Message, string? Seen) Lost)> Claim(int _)
        {
            var (got, error) = await FidelityContext.Capture(() => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET seats = seats + :one",
                ConditionExpression = "seats < :cap",
                ExpressionAttributeValues = Item((":one", N("1")), (":cap", N(Cap.ToString(CultureInfo.InvariantCulture)))),
                ReturnValues = ReturnValue.UPDATED_NEW,
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            }));
            if (error is null)
            {
                return ("won", int.Parse(got!.Attributes["seats"].N, CultureInfo.InvariantCulture), default);
            }

            var seen = error.OldItem()?.GetValueOrDefault("seats")?.N;
            return ("lost", 0, (error.Code, error.Message, seen));
        }

        List<(string Outcome, int Won, (string? Code, string? Message, string? Seen) Lost)> results;
        using (ctx.Concurrently())
        {
            results = [.. await Task.WhenAll(Enumerable.Range(0, Callers).Select(i => FidelityTime.Run(() => Claim(i), cancellationToken)))];
        }

        var won = results.Where(r => r.Outcome == "won").Select(r => r.Won).Order().ToList();
        var lost = results.Where(r => r.Outcome == "lost").Select(r => r.Lost).ToList();
        Ensure(
            won.SequenceEqual(Enumerable.Range(1, Cap)),
            $"successful increments returned {Py.Repr(won)}; each must see the latest value, giving 1..{Cap} once each");
        var capText = Cap.ToString(CultureInfo.InvariantCulture);
        Ensure(
            lost.SequenceEqual(Enumerable.Repeat<(string?, string?, string?)>(("ConditionalCheckFailedException", "The conditional request failed", capText), Callers - Cap)),
            $"refused increments were {Py.Repr(lost)}; each must be refused against the item already at {Cap}");
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Item(("pk", S("event-42")), ("seats", N(capText)))),
            $"the counter finished as {Py.Repr(final)}, expected {Cap}");
    }
}
