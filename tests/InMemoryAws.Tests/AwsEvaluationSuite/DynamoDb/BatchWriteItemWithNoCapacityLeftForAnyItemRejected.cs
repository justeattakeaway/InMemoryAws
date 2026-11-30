// Translated from behavioral/dynamodb/check_batch_write_item_with_no_capacity_left_for_any_item_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-item-with-no-capacity-left-for-any-item-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteItemWithNoCapacityLeftForAnyItemRejected
{
    private const string Check = "batch-write-item-with-no-capacity-left-for-any-item-rejected";

    // Each item weighs about 350 write units, so a few batches drain a 1-WCU table and its burst.
    private static readonly string Payload = new('q', 350 * 1024);
    private const int PerCall = 3;
    private const int MaxCalls = 6;
    private const string RefusalText =
        "The level of configured provisioned throughput for the table was exceeded. " +
        "Consider increasing your provisioning level with the UpdateTable API.";

    /// <summary>
    /// Once a 1-WCU table has no write capacity for any item of a batch, BatchWriteItem raises
    /// ProvisionedThroughputExceededException naming the table, and none of that batch is written.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_BatchWriteItem.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so a 1-WCU table accepts every ~1 MB batch")]
    [DisplayName("dynamodb.batch-write-item-with-no-capacity-left-for-any-item-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The SDK retries this exception by default; one attempt shows the refusal itself.
        var writer = ctx.DynamoClient(maxAttempts: 1);
        var ddb = ctx.DynamoClient(maxAttempts: 11);

        var twin = await MakeTable(ctx, ddb, "ondemand", provisioned: false);
        var subject = await MakeTable(ctx, ddb, "onewcu", provisioned: true);
        var subjectArn = (await ddb.DescribeTableAsync(subject)).Table.TableArn;

        // Before any heavy batch, a one-unit put is accepted whole by the 1-WCU table and lands.
        var first = await writer.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new() { [subject] = [new WriteRequest { PutRequest = new PutRequest { Item = Item(("pk", S("small"))) } }] },
        });
        Ensure(
            first.UnprocessedItems is not { Count: > 0 },
            $"a one-unit put to the 1-WCU table was left unprocessed: {first.UnprocessedItems?.GetValueOrDefault(subject)?.Count ?? 0} item(s)");
        Ensure(await Present(ddb, subject, "small"), "the accepted one-unit put is not readable");

        (List<string> Keys, AwsError Error)? refused = null;
        var acceptedCalls = 0;
        for (var call = 0; call < MaxCalls; call++)
        {
            var keys = Enumerable.Range(0, PerCall).Select(i => $"batch{call}#item{i}").ToList();
            var (output, error) = await FidelityContext.Capture(() => writer.BatchWriteItemAsync(new BatchWriteItemRequest
            {
                RequestItems = new() { [subject] = Puts(keys) },
            }));
            if (error is not null)
            {
                refused = (keys, error);
                break;
            }

            acceptedCalls++;
            var left = output!.UnprocessedItems?.GetValueOrDefault(subject) ?? [];
            Ensure(
                left.Count < PerCall,
                $"call {call} answered 200 with all {PerCall} puts unprocessed; a batch with " +
                $"no item processed for want of throughput must raise instead: {left.Count} left");
        }

        Ensure(
            refused is not null,
            $"{MaxCalls} batches of {PerCall} ~350 KB puts were all at least partly " +
            "accepted by a table provisioned at 1 WCU; the write capacity was never enforced");
        var (refusedKeys, response) = refused.Value;
        Ensure(
            response.CodeAndMessage() == ("ProvisionedThroughputExceededException", RefusalText),
            $"after {acceptedCalls} accepted batches the refusal was {Py.Repr(response.CodeAndMessage())}");
        var reasons = (response.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons?
            .Select(r => (r.Reason, r.Resource)).ToList();
        Ensure(
            reasons is { Count: 1 } && reasons[0] == ("TableWriteProvisionedThroughputExceeded", subjectArn),
            $"ThrottlingReasons was {Py.Repr(reasons)}; expected one table-write reason naming the table");

        var written = new List<string>();
        foreach (var k in refusedKeys)
        {
            if (await Present(ddb, subject, k))
            {
                written.Add(k);
            }
        }

        Ensure(written.Count == 0, $"items of the refused batch were written anyway: {Py.Repr(written)}");

        // The identical batch on an on-demand table is accepted whole and lands.
        var accepted = await writer.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = new() { [twin] = Puts(refusedKeys) } });
        Ensure(
            accepted.UnprocessedItems is not { Count: > 0 },
            $"the on-demand table left items unprocessed: {accepted.UnprocessedItems?.GetValueOrDefault(twin)?.Count ?? 0}");
        var landed = new List<string>();
        foreach (var k in refusedKeys)
        {
            if (await Present(ddb, twin, k))
            {
                landed.Add(k);
            }
        }

        Ensure(landed.SequenceEqual(refusedKeys), $"the on-demand table holds {Py.Repr(landed)} of {Py.Repr(refusedKeys)}");
    }

    private static async Task<string> MakeTable(FidelityContext ctx, IAmazonDynamoDB ddb, string label, bool provisioned)
    {
        var name = FidelityContext.UniqueName($"sim2real-bwcap-{label}-");
        var shape = new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        };
        if (provisioned)
        {
            shape.ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 };
        }
        else
        {
            shape.BillingMode = BillingMode.PAY_PER_REQUEST;
        }

        await ddb.CreateTableAsync(shape);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
        return name;
    }

    private static List<WriteRequest> Puts(IEnumerable<string> keys) =>
        [.. keys.Select(k => new WriteRequest { PutRequest = new PutRequest { Item = Item(("pk", S(k)), ("body", S(Payload))) } })];

    private static async Task<bool> Present(IAmazonDynamoDB ddb, string table, string key)
    {
        var got = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = Item(("pk", S(key))),
            ConsistentRead = true,
            ProjectionExpression = "pk",
        });
        return got.Item is { Count: > 0 };
    }
}
