// Translated from behavioral/dynamodb/check_update_item_increment_on_large_item_throttled_at_one_wcu_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-increment-on-large-item-throttled-at-one-wcu-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIncrementOnLargeItemThrottledAtOneWcuRejected
{
    private const string Check = "update-item-increment-on-large-item-throttled-at-one-wcu-rejected";

    // Roughly 372 KB of item, so each write to it is billed about 372 WCU against a 1 WCU table.
    private static readonly string Body = new('q', 380_000);
    private const double ItemWcu = 372.0;
    // Twelve such writes are far beyond the 300 seconds of unused capacity DynamoDB retains for bursts.
    private const int MaxIncrements = 12;
    private const string Throttled =
        "The level of configured provisioned throughput for the table was exceeded. " +
        "Consider increasing your provisioning level with the UpdateTable API.";

    /// <summary>
    /// An UpdateItem on a large item bills its full size, so on a 1-WCU table small increments soon
    /// meet ProvisionedThroughputExceededException naming the table; the refused increment is not
    /// applied and the stored tally equals the accepted increments.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/read-write-operations.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/burst-adaptive-capacity.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "Provisioned write capacity is not enforced, so no increment on the large item is ever throttled with ProvisionedThroughputExceededException")]
    [DisplayName("dynamodb.update-item-increment-on-large-item-throttled-at-one-wcu-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // Throttles must reach the check rather than be absorbed by SDK retries.
        var once = ctx.DynamoClient(maxAttempts: 1);
        var ddb = ctx.Dynamo;

        var table = FidelityContext.UniqueName("sim2real-uiwcu-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(async () =>
        {
            try
            {
                await ddb.DeleteTableAsync(table);
            }
            catch (ResourceNotFoundException)
            {
            }
        });
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = (await ddb.DescribeTableAsync(table)).Table.TableArn;

        // Legal neighbour: the same increment on a tiny item costs one unit and is accepted.
        var small = await Bump(once, table, "tiny");
        Ensure(
            small.ConsumedCapacity?.CapacityUnits == 1.0,
            $"an increment on a tiny item was billed {Py.Repr(small.ConsumedCapacity)}, expected 1.0 unit");

        var seeded = await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = Item(("pk", S("bulky")), ("tally", N("0")), ("body", S(Body))),
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        });
        Ensure(
            seeded.ConsumedCapacity?.CapacityUnits == ItemWcu,
            $"writing the large item was billed {Py.Repr(seeded.ConsumedCapacity)}, expected {ItemWcu.ToString("0.0", CultureInfo.InvariantCulture)}");

        var accepted = 0;
        AwsError? refusal = null;
        for (var i = 0; i < MaxIncrements; i++)
        {
            var (resp, error) = await FidelityContext.Capture(() => Bump(once, table, "bulky"));
            if (error is not null)
            {
                refusal = error;
                break;
            }

            accepted++;
            var billed = resp!.ConsumedCapacity?.CapacityUnits;
            Ensure(
                billed == ItemWcu,
                $"increment {accepted} on the large item was billed {Py.Repr(billed)}, expected the full " +
                $"item size of {ItemWcu.ToString("0.0", CultureInfo.InvariantCulture)} units");
        }

        Ensure(
            accepted >= 1,
            "the first increment on the ~372 KB item was refused on a fresh 1-WCU table, so its " +
            $"billed size was never returned: {refusal}");
        Ensure(
            refusal is not null,
            $"all {MaxIncrements} increments on a ~{ItemWcu:0} KB item were accepted by a " +
            "table provisioned at 1 WCU");
        Ensure(
            refusal.Code == "ProvisionedThroughputExceededException",
            $"the over-capacity increment was refused with {Py.Repr(refusal.Code)}");
        Ensure(refusal.Message == Throttled, $"the refusal message was {Py.Repr(refusal.Message)}");
        var reasons = ((refusal.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons ?? [])
            .Select(r => (r.Reason, r.Resource))
            .ToList();
        Ensure(
            reasons.Count == 1 && reasons[0] == ("TableWriteProvisionedThroughputExceeded", tableArn),
            $"ThrottlingReasons were {Py.Repr(reasons.Select(r => r.Reason).ToList())} naming " +
            $"{reasons.Count(r => r.Resource == tableArn)} of {reasons.Count} entries as this table; " +
            "expected one TableWriteProvisionedThroughputExceeded entry for the table");

        var stored = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("bulky"))),
            ConsistentRead = true,
            ProjectionExpression = "tally",
        })).Item;
        Ensure(
            Py.Equal(stored["tally"], N(accepted.ToString(CultureInfo.InvariantCulture))),
            $"the large item's tally is {Py.Repr(stored["tally"])} after {accepted} accepted increments and " +
            "one refused; a throttled UpdateItem must change nothing");
        var tiny = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("tiny"))),
            ConsistentRead = true,
        })).Item;
        Ensure(Py.Equal(tiny["tally"], N("1")), $"the tiny item's tally is {Py.Repr(tiny["tally"])}, expected 1");
    }

    /// <summary>The check's <c>_bump</c>: ADD 1 to the item's tally, returning its consumed capacity.</summary>
    private static Task<UpdateItemResponse> Bump(IAmazonDynamoDB ddb, string table, string key) =>
        ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S(key))),
            UpdateExpression = "ADD tally :inc",
            ExpressionAttributeValues = Item((":inc", N("1"))),
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        });
}
