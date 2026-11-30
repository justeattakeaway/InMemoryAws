// Translated from behavioral/dynamodb/check_get_item_past_read_capacity_names_table_read_reason_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.get-item-past-read-capacity-names-table-read-reason-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetItemPastReadCapacityNamesTableReadReasonRejected
{
    private const string Check = "get-item-past-read-capacity-names-table-read-reason-rejected";

    // A strongly consistent read of this item costs about 95 read units, so a 1-RCU table and its
    // burst run out after a few reads; the cap bounds the burst and the loop stops at the refusal.
    private static readonly string Body = new('r', 380 * 1024);
    private const int MaxReads = 25;
    private const string Said =
        "The level of configured provisioned throughput for the table was exceeded. " +
        "Consider increasing your provisioning level with the UpdateTable API.";

    /// <summary>
    /// Strongly consistent GetItem calls past a 1-RCU table's read capacity are refused with
    /// ProvisionedThroughputExceededException whose ThrottlingReasons names a table read limit.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_ThrottlingReason.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so a 1-RCU table serves every read")]
    [DisplayName("dynamodb.get-item-past-read-capacity-names-table-read-reason-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // One attempt per call, so the SDK does not retry the refusal away.
        var once = ctx.DynamoClient(maxAttempts: 1);
        var ddb = ctx.Dynamo;

        var small = await MakeTable(ctx, ddb, "onercu", new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 });
        var roomy = await MakeTable(ctx, ddb, "ondemand", null);
        var smallArn = (await ddb.DescribeTableAsync(small)).Table.TableArn;
        var key = Item(("id", S("heavy")));
        foreach (var table in new[] { small, roomy })
        {
            await ddb.PutItemAsync(table, Item(("id", S("heavy")), ("body", S(Body))));
        }

        var served = 0;
        AwsError? refusal = null;
        for (var i = 0; i < MaxReads; i++)
        {
            var (got, error) = await FidelityContext.Capture(
                () => once.GetItemAsync(new GetItemRequest { TableName = small, Key = key, ConsistentRead = true }));
            if (error is not null)
            {
                refusal = error;
                break;
            }

            var body = got?.Item?.GetValueOrDefault("body")?.S;
            Ensure(
                body == Body,
                $"read {Py.Repr(served)} returned a body of length {Py.Repr((body ?? "").Length)}, not the " +
                $"{Py.Repr(Body.Length)} characters written");
            served++;
        }

        Ensure(
            refusal is not null,
            $"all {Py.Repr(MaxReads)} strongly consistent ~95-unit reads were served by a table " +
            "provisioned at 1 RCU; its read capacity was never enforced");
        Ensure(
            refusal.CodeAndMessage() == ("ProvisionedThroughputExceededException", Said),
            $"after {Py.Repr(served)} served reads the refusal was {Py.Repr(new Dictionary<string, object?> { ["Code"] = refusal.Code, ["Message"] = refusal.Message })}");
        var why = (refusal.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons?
            .Select(r => new Dictionary<string, object?>(StringComparer.Ordinal) { ["reason"] = r.Reason, ["resource"] = r.Resource })
            .ToList();
        Ensure(
            Py.Equal(why, new[] { new Dictionary<string, object?> { ["reason"] = "TableReadProvisionedThroughputExceeded", ["resource"] = smallArn } }),
            $"ThrottlingReasons was {Py.Repr(why)}; expected one table-read reason naming the table");

        // The same read on an on-demand table holding the same item is served.
        var twin = await once.GetItemAsync(new GetItemRequest { TableName = roomy, Key = key, ConsistentRead = true });
        var twinBody = twin.Item?.GetValueOrDefault("body")?.S;
        Ensure(twinBody == Body, $"the on-demand table returned a body of length {Py.Repr((twinBody ?? "").Length)}");
    }

    /// <summary>The check's <c>_table</c>: a table keyed by <c>id</c>, provisioned at <paramref name="throughput"/> or on demand, existing.</summary>
    private static async Task<string> MakeTable(FidelityContext ctx, IAmazonDynamoDB ddb, string tag, ProvisionedThroughput? throughput)
    {
        var table = FidelityContext.UniqueName($"sim2real-rdcap-{tag}-");
        var request = new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        };
        if (throughput is not null)
        {
            request.ProvisionedThroughput = throughput;
        }
        else
        {
            request.BillingMode = BillingMode.PAY_PER_REQUEST;
        }

        await ddb.CreateTableAsync(request);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        return table;
    }
}
