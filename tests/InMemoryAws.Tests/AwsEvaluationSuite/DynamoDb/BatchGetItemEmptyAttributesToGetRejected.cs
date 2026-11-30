// Translated from behavioral/dynamodb/check_batch_get_item_empty_attributes_to_get_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-get-item-empty-attributes-to-get-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchGetItemEmptyAttributesToGetRejected
{
    private const string Check = "batch-get-item-empty-attributes-to-get-rejected";

    /// <summary>
    /// BatchGetItem projects a one-name AttributesToGet list per table but refuses an empty one,
    /// so a projected batch read either names at least one attribute or is not served.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-get-item-empty-attributes-to-get-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // Config(parameter_validation=False): the .NET SDK doesn't validate client-side.
        var table = FidelityContext.UniqueName("sim2real-bgi-atg-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var stored = Item(("pk", S("row-1")), ("colour", S("teal")), ("size", N("7")));
        await ddb.PutItemAsync(table, stored);

        BatchGetItemRequest Read(List<string> names) => new()
        {
            RequestItems = new()
            {
                [table] = new KeysAndAttributes { Keys = [Item(("pk", S("row-1")))], AttributesToGet = names, ConsistentRead = true },
            },
        };

        // The legal neighbour: one attribute name returns only that attribute, no key added.
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(60);
        BatchGetItemResponse got;
        while (true)
        {
            got = await ddb.BatchGetItemAsync(Read(["colour"]));
            if (got.UnprocessedKeys is not { Count: > 0 })
            {
                break;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"the key stayed unprocessed for 60 s: {Py.Repr(got.UnprocessedKeys)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var rows = got.Responses[table];
        Ensure(
            rows.Count == 1 && Py.Equal(rows[0], Item(("colour", S("teal")))),
            $"AttributesToGet ['colour'] returned {Py.Repr(rows)}, expected only the colour attribute");

        var refused = (await Refusal(
            () => ddb.BatchGetItemAsync(Read([])),
            answer => $"the request was expected to be refused but returned {answer}")).CodeAndMessage();
        var expected = (
            "ValidationException",
            "1 validation error detected: Value at " +
            $"'RequestItems.{table}.member.AttributesToGet' failed to satisfy constraint: " +
            "Member must have length greater than or equal to 1");
        Ensure(refused == expected, $"an empty AttributesToGet answered {Py.Repr(refused)}, expected {Py.Repr(expected)}");

        // The refused read changed nothing: the whole item is still served.
        var whole = await ddb.ConsistentItem(table, Item(("pk", S("row-1"))));
        Ensure(Py.Equal(whole, stored), $"the item read back as {Py.Repr(whole)}");
    }
}
