// Translated from behavioral/dynamodb/check_put_item_type_mismatch_on_second_gsi_sort_component_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-type-mismatch-on-second-gsi-sort-component-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemTypeMismatchOnSecondGsiSortComponentRejected
{
    private const string Check = "put-item-type-mismatch-on-second-gsi-sort-component-rejected";
    private const string Index = "by-shelf-and-level";

    /// <summary>
    /// PutItem whose second GSI sort-key attribute has the wrong type is refused naming that
    /// attribute and the index, and writes nothing; the same item with the declared type is stored
    /// and indexed.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-type-mismatch-on-second-gsi-sort-component-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-msk-puttype-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new AttributeDefinition("sku", ScalarAttributeType.S),
                new AttributeDefinition("outlet", ScalarAttributeType.S),
                new AttributeDefinition("shelf", ScalarAttributeType.S),
                new AttributeDefinition("level", ScalarAttributeType.N),
            ],
            KeySchema = [new KeySchemaElement("sku", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema =
                    [
                        new KeySchemaElement("outlet", KeyType.HASH),
                        new KeySchemaElement("shelf", KeyType.RANGE),
                        new KeySchemaElement("level", KeyType.RANGE),
                    ],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        static Dictionary<string, AttributeValue> ItemWith(AttributeValue level) =>
            Item(("sku", S("sku-1")), ("outlet", S("north")), ("shelf", S("A")), ("level", level));

        Task<Dictionary<string, AttributeValue>?> Stored() => ddb.ConsistentItem(table, Item(("sku", S("sku-1"))));

        var got = (await Refusal(
            () => ddb.PutItemAsync(table, ItemWith(S("3"))),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        var expected = "One or more parameter values were invalid: Type mismatch for Index Key level " +
            $"Expected: N Actual: S IndexName: {Index}";
        Ensure(
            got == ("ValidationException", expected),
            $"a string in the Number sort-key attribute must be refused as {Py.Repr(("ValidationException", expected))}; " +
            $"got {Py.Repr(got)}");
        Ensure(await Stored() is null, $"the refused PutItem left an item behind: {Py.Repr(await Stored())}");

        await ddb.PutItemAsync(table, ItemWith(N("3")));
        Ensure(Py.Equal(await Stored(), ItemWith(N("3"))), $"the well-typed PutItem stored {Py.Repr(await Stored())}");
        var hits = await GsiUntil(ctx, () => ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            IndexName = Index,
            KeyConditionExpression = "outlet = :s AND shelf = :h AND #lv = :l",
            ExpressionAttributeNames = Names(("#lv", "level")),
            ExpressionAttributeValues = Item((":s", S("north")), (":h", S("A")), (":l", N("3"))),
        }));
        var skus = hits.Select(h => h["sku"].S).ToList();
        Ensure(skus.SequenceEqual(["sku-1"]), $"the index query returned {Py.Repr(hits)}");
    }

    /// <summary>The check's <c>_until(ctx, read, lambda found: len(found) > 0)</c> over a query's items.</summary>
    internal static async Task<List<Dictionary<string, AttributeValue>>> GsiUntil(
        FidelityContext ctx, Func<Task<QueryResponse>> read, Func<List<Dictionary<string, AttributeValue>>, bool>? ok = null, double capSeconds = 120.0, double everySeconds = 2.0)
    {
        ok ??= found => found.Count > 0;
        var stop = FidelityTime.UtcNow + TimeSpan.FromSeconds(capSeconds);
        while (true)
        {
            var value = (await read()).Items ?? [];
            if (ok(value))
            {
                return value;
            }

            if (FidelityTime.UtcNow >= stop || ctx.TimeLeftSeconds <= everySeconds + 30)
            {
                throw Fail($"condition never held; last value {Py.Repr(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(everySeconds));
        }
    }
}
