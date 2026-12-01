// Translated from behavioral/dynamodb/check_transact_get_items_empty_list_rejected_hundred_served_in_order.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-get-items-empty-list-rejected-hundred-served-in-order</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactGetItemsEmptyListRejectedHundredServedInOrder
{
    private const string Check = "transact-get-items-empty-list-rejected-hundred-served-in-order";
    private static readonly Dictionary<int, string> Present = new() { [7] = "seven", [50] = "fifty", [99] = "ninety-nine" };

    /// <summary>
    /// TransactGetItems refuses an empty TransactItems list, and serves 1 and exactly 100 gets with
    /// one response per get in request order, empty where no item is stored.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-get-items-empty-list-rejected-hundred-served-in-order")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // Config(parameter_validation=False): the .NET SDK doesn't validate client-side.
        var raw = ddb;
        var table = FidelityContext.UniqueName("sim2real-tget-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("slot", ScalarAttributeType.N)],
            KeySchema = [new KeySchemaElement("slot", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        foreach (var (slot, label) in Present)
        {
            await ddb.PutItemAsync(table, Item(("slot", N($"{slot}")), ("label", S(label))));
        }

        var got = (await Refusal(
            () => raw.TransactGetItemsAsync(new TransactGetItemsRequest { TransactItems = [] }),
            result => $"the call was expected to be refused but returned {result}")).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Value at 'TransactItems' failed to satisfy constraint: " +
                "Member must have length greater than or equal to 1"),
            $"an empty TransactItems list answered {Py.Repr(got)}");

        var single = Boto((await raw.TransactGetItemsAsync(new TransactGetItemsRequest { TransactItems = Gets(table, [50]) })).Responses);
        Ensure(
            Py.Equal(single, new[] { new Dictionary<string, object?> { ["Item"] = Item(("slot", N("50")), ("label", S("fifty"))) } }),
            $"a one-get transaction returned {Py.Repr(single)}");

        // Highest slot first, so a target that sorts by key instead of keeping request order fails.
        var order = Enumerable.Range(0, 100).Reverse().ToList();
        var responses = Boto((await raw.TransactGetItemsAsync(new TransactGetItemsRequest { TransactItems = Gets(table, order) })).Responses);
        Ensure(responses.Count == 100, $"100 gets returned {responses.Count} responses");
        var expected = order.Select(i => Present.TryGetValue(i, out var label)
            ? new Dictionary<string, object?> { ["Item"] = Item(("slot", N($"{i}")), ("label", S(label))) }
            : []).ToList();
        var wrong = order.Zip(responses, expected)
            .Where(t => !Py.Equal(t.Second, t.Third))
            .Select(t => (t.First, t.Second))
            .ToList();
        Ensure(wrong.Count == 0, $"{wrong.Count} response(s) did not match their get, first: {Py.Repr(wrong.Take(3).ToList())}");
    }

    private static List<TransactGetItem> Gets(string table, IEnumerable<int> indices) =>
        [.. indices.Select(i => new TransactGetItem { Get = new Get { TableName = table, Key = Item(("slot", N($"{i}"))) } })];

    /// <summary>Responses as boto3 hands them back: <c>{"Item": ...}</c>, or <c>{}</c> where no item is stored.</summary>
    private static List<Dictionary<string, object?>> Boto(List<ItemResponse>? responses) =>
        [.. (responses ?? []).Select(r => r.Item is null ? new Dictionary<string, object?>() : new Dictionary<string, object?> { ["Item"] = r.Item })];
}
