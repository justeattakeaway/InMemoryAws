// Translated from behavioral/dynamodb/check_concurrent_if_not_exists_counter_seeds_an_absent_item_once.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.concurrent-if-not-exists-counter-seeds-an-absent-item-once</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConcurrentIfNotExistsCounterSeedsAnAbsentItemOnce
{
    private const string Check = "concurrent-if-not-exists-counter-seeds-an-absent-item-once";
    private const int Writers = 8;
    private const int Seed = 40;
    private const int Step = 7;

    /// <summary>
    /// Parallel `SET c = if_not_exists(c, :seed) + :step` updates on an item that does not exist
    /// yet apply one after another: the seed is used once and each writer sees a distinct total.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.concurrent-if-not-exists-counter-seeds-an-absent-item-once")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-seedctr-");
        await ddb.CreateKeyedTable(table, "name", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var key = Item(("name", S("page-views")));
        var absent = await ddb.ConsistentItem(table, key);
        Ensure(absent is null, $"the counter item exists before any update: {Py.Repr(absent)}");

        async Task<int> Bump()
        {
            var resp = await ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #c = if_not_exists(#c, :seed) + :step",
                ExpressionAttributeNames = Names(("#c", "views")),
                ExpressionAttributeValues = Item((":seed", Number(Seed)), (":step", Number(Step))),
                ReturnValues = ReturnValue.UPDATED_NEW,
            });
            return int.Parse(resp.Attributes["views"].N, CultureInfo.InvariantCulture);
        }

        List<int> seen;
        using (ctx.Concurrently())
        {
            seen = [.. (await Task.WhenAll(Enumerable.Range(0, Writers).Select(_ => FidelityTime.Run(Bump)))).Order()];
        }

        var expected = Enumerable.Range(1, Writers).Select(n => Seed + Step * n).ToList();
        Ensure(
            seen.SequenceEqual(expected),
            $"the {Writers} updates returned totals {Py.Repr(seen)}; serialized updates give {Py.Repr(expected)}");

        var final = await ddb.ConsistentItem(table, key);
        Ensure(final is not null, "no counter item after the updates");
        Ensure(
            Py.Equal(final, Item(("name", S("page-views")), ("views", Number(expected[^1])))),
            $"the counter item reads {Py.Repr(final)}; expected views={expected[^1]}");
    }

    private static AttributeValue Number(int value) => N(value.ToString(CultureInfo.InvariantCulture));
}
