// Translated from behavioral/dynamodb/check_batch_write_item_one_table_keyed_by_name_and_arn_over_25_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-item-one-table-keyed-by-name-and-arn-over-25-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteItemOneTableKeyedByNameAndArnOver25Rejected
{
    private const string Check = "batch-write-item-one-table-keyed-by-name-and-arn-over-25-rejected";
    private const string TooMany = "Too many items requested for the BatchWriteItem call";

    /// <summary>
    /// When one table is keyed by both its name and its ARN, only one entry is applied, in full,
    /// yet both count toward the 25-request cap: 12+13 lands one entry's keys and charges only them,
    /// and 13+13 is refused and writes nothing.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_BatchWriteItem.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-item-one-table-keyed-by-name-and-arn-over-25-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-bwi-twokeys-");
        var created = await ddb.CreateKeyedTable(name, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, name));
        var arn = created.TableDescription.TableArn;
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);

        // Limit neighbour: 12 entries under the name and 13 under the ARN make 25 requests.
        var byName = Enumerable.Range(0, 12).Select(i => $"name-{i:00}").ToList();
        var byArn = Enumerable.Range(0, 13).Select(i => $"arn-{i:00}").ToList();
        var accepted = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new() { [name] = Puts(byName), [arn] = Puts(byArn) },
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        });
        Ensure(
            accepted.UnprocessedItems is { Count: 0 },
            $"a 25-request call left UnprocessedItems {Py.Repr(accepted.UnprocessedItems)}");
        var afterControl = await Stored(ddb, name);
        Ensure(
            afterControl.SequenceEqual(byName) || afterControl.SequenceEqual(byArn),
            $"the table holds {Py.Repr(afterControl)}; expected exactly one entry's keys, either the 12 " +
            "name-keyed ones or the 13 ARN-keyed ones, never both or a mix");
        var winnerKey = afterControl.SequenceEqual(byName) ? name : arn;
        var consumed = (accepted.ConsumedCapacity ?? []).Select(c => (c.TableName, c.CapacityUnits)).ToList();
        Ensure(
            consumed is { Count: 1 } && consumed[0] == (winnerKey, (double?)afterControl.Count),
            $"ConsumedCapacity was {Py.Repr(consumed)}; expected one entry under the applied entry's key form " +
            $"charging its {afterControl.Count} one-unit puts");

        // One past the cap: 13 + 13 is 26 requests, even though only 13 would be applied.
        var overName = Enumerable.Range(0, 13).Select(i => $"over-name-{i:00}").ToList();
        var overArn = Enumerable.Range(0, 13).Select(i => $"over-arn-{i:00}").ToList();
        var (code, msg) = (await Refusal(
            () => ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = new() { [name] = Puts(overName), [arn] = Puts(overArn) } }),
            result => $"expected the call to be refused, but it succeeded: {result}")).CodeAndMessage();
        Ensure(
            (code, msg) == ("ValidationException", TooMany),
            $"13 requests under the name plus 13 under the ARN answered {Py.Repr(code)} {Py.Repr(msg)}; " +
            $"expected ValidationException {Py.Repr(TooMany)}");
        var afterOver = await Stored(ddb, name);
        Ensure(
            afterOver.SequenceEqual(afterControl),
            $"the refused 26-request call changed the table to {Py.Repr(afterOver)}; expected {Py.Repr(afterControl)}");
    }

    private static List<WriteRequest> Puts(IEnumerable<string> keys) =>
        [.. keys.Select(pk => new WriteRequest { PutRequest = new PutRequest { Item = Item(("pk", S(pk)), ("tag", S("w"))) } })];

    /// <summary>Every partition key the table holds, read with a strongly consistent paginated Scan.</summary>
    private static async Task<List<string>> Stored(IAmazonDynamoDB ddb, string table)
    {
        var keys = new List<string>();
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true, ExclusiveStartKey = start });
            keys.AddRange(page.Items.Select(item => item["pk"].S));
            start = page.LastEvaluatedKey is { Count: > 0 } next ? next : null;
        }
        while (start is not null);

        return Sorted(keys);
    }
}
