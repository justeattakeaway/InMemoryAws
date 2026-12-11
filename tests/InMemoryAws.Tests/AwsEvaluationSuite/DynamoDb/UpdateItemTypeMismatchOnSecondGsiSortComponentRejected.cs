// Translated from behavioral/dynamodb/check_update_item_type_mismatch_on_second_gsi_sort_component_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-type-mismatch-on-second-gsi-sort-component-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemTypeMismatchOnSecondGsiSortComponentRejected
{
    private const string Check = "update-item-type-mismatch-on-second-gsi-sort-component-rejected";
    private const string Index = "by-route-and-stop";

    /// <summary>
    /// UpdateItem setting a GSI's second sort-key attribute to the wrong type is refused naming
    /// that attribute and the index, leaving the item and its index entry as they were; a well-typed
    /// SET of the same attribute moves the index entry.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-type-mismatch-on-second-gsi-sort-component-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-msk-updtype-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new AttributeDefinition("trip", ScalarAttributeType.S),
                new AttributeDefinition("line", ScalarAttributeType.S),
                new AttributeDefinition("dir", ScalarAttributeType.S),
                new AttributeDefinition("stop", ScalarAttributeType.N),
            ],
            KeySchema = [new KeySchemaElement("trip", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema =
                    [
                        new KeySchemaElement("line", KeyType.HASH),
                        new KeySchemaElement("dir", KeyType.RANGE),
                        new KeySchemaElement("stop", KeyType.RANGE),
                    ],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("trip", S("t-1")));
        var original = Item(("trip", S("t-1")), ("line", S("L7")), ("dir", S("east")), ("stop", N("4")));
        await ddb.PutItemAsync(table, original);

        Task<Dictionary<string, AttributeValue>?> Stored() => ddb.ConsistentItem(table, key);

        async Task<List<Dictionary<string, AttributeValue>>> AtStop(string n) => (await ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            IndexName = Index,
            KeyConditionExpression = "line = :l AND dir = :d AND #st = :n",
            ExpressionAttributeNames = Names(("#st", "stop")),
            ExpressionAttributeValues = Item((":l", S("L7")), (":d", S("east")), (":n", N(n))),
        })).Items ?? [];

        static List<string> Trips(List<Dictionary<string, AttributeValue>> hits) => [.. hits.Select(h => h["trip"].S)];

        var first = await Until(ctx, () => AtStop("4"), found => found.Count > 0, Py.Repr);
        Ensure(Trips(first).SequenceEqual(["t-1"]), $"the index held {Py.Repr(first)} at stop 4");

        Task<UpdateItemResponse> SetStop(AttributeValue value) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #st = :v",
            ExpressionAttributeNames = Names(("#st", "stop")),
            ExpressionAttributeValues = Item((":v", value)),
        });

        var got = (await Refusal(
            () => SetStop(S("9")),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        var expected = "One or more parameter values were invalid: Type mismatch for Index Key stop " +
            $"Expected: N Actual: S IndexName: {Index}";
        Ensure(
            got == ("ValidationException", expected),
            "SET of a string into the Number sort-key attribute must be refused as " +
            $"{Py.Repr(("ValidationException", expected))}; got {Py.Repr(got)}");
        Ensure(Py.Equal(await Stored(), original), $"the refused UpdateItem changed the item to {Py.Repr(await Stored())}");
        var (kept, wrong) = (await AtStop("4"), await AtStop("9"));
        Ensure(
            Trips(kept).SequenceEqual(["t-1"]) && wrong.Count == 0,
            $"after the refused UpdateItem the index held {Py.Repr(kept)} at stop 4 and {Py.Repr(wrong)} at stop 9");

        await SetStop(N("9"));
        var moved9 = Item(("trip", S("t-1")), ("line", S("L7")), ("dir", S("east")), ("stop", N("9")));
        Ensure(Py.Equal(await Stored(), moved9), $"the well-typed SET stored {Py.Repr(await Stored())}");
        var moved = await Until(
            ctx,
            async () => (await AtStop("9"), await AtStop("4")),
            r => r.Item1.Count == 1 && r.Item2.Count == 0,
            r => Py.Repr((r.Item1, r.Item2)));
        Ensure(Trips(moved.Item1).SequenceEqual(["t-1"]), $"the index held {Py.Repr(moved.Item1)} at stop 9");
    }

    /// <summary>Repeat <paramref name="read"/> until <paramref name="ok"/>(value); raise with the last value when the bound is spent.</summary>
    private static async Task<T> Until<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> ok, Func<T, string> show, double capSeconds = 120.0, double everySeconds = 2.0)
    {
        var stop = FidelityTime.UtcNow + TimeSpan.FromSeconds(capSeconds);
        while (true)
        {
            var value = await read();
            if (ok(value))
            {
                return value;
            }

            if (FidelityTime.UtcNow >= stop || ctx.TimeLeftSeconds <= everySeconds + 30)
            {
                throw Fail($"condition never held; last value {show(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(everySeconds));
        }
    }
}
