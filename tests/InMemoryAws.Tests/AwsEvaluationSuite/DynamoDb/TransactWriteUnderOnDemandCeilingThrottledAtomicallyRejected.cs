// Translated from behavioral/dynamodb/check_transact_write_under_on_demand_ceiling_throttled_atomically_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-under-on-demand-ceiling-throttled-atomically-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteUnderOnDemandCeilingThrottledAtomicallyRejected
{
    private const string Check = "transact-write-under-on-demand-ceiling-throttled-atomically-rejected";

    // About 190 KB per item; a transactional write bills twice the item size, so each two-item
    // transaction costs several hundred write units against a one-unit ceiling.
    private static readonly string Payload = new('t', 190_000);
    private const int TxAttempts = 12;
    private const string CeilingMessage = "Throughput exceeds the maximum OnDemandThroughput configured on table or index";

    /// <summary>
    /// Under a one-unit on-demand write ceiling, a TransactWriteItems of two large puts is refused
    /// whole with ThrottlingException and a table write-ceiling reason, storing neither put, while
    /// accepted ones stored both; once the ceiling is removed the identical transaction stores both.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/on-demand-capacity-mode-max-throughput.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "on-demand throughput ceilings are never enforced, so a one-unit write ceiling accepts every ~760-unit transaction")]
    [DisplayName("dynamodb.transact-write-under-on-demand-ceiling-throttled-atomically-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // A throttle has to reach the check instead of being absorbed by SDK retries.
        var single = ctx.DynamoClient(maxAttempts: 1);
        var ddb = ctx.Dynamo;

        var table = FidelityContext.UniqueName("sim2real-odtx-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            OnDemandThroughput = new OnDemandThroughput { MaxWriteRequestUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table));
        var tableArn = (await Active(ddb, table, ctx)).TableArn;
        Ensure(
            Regex.IsMatch(tableArn, $@"\Aarn:aws[a-z-]*:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(table)}\z"),
            $"the table ARN has an unexpected form: {Py.Repr(tableArn)}");

        // Legal neighbour: a transaction of two tiny puts costs four units and is accepted.
        var small = await single.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems = Pair(table, 99, "x"),
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        });
        var billed = small.ConsumedCapacity.Select(c => c.CapacityUnits).ToList();
        Ensure(billed.SequenceEqual([4.0]), $"two tiny transactional puts were billed {Py.Repr(billed)}, expected [4.0]");

        var committed = new List<int>();
        var refusedN = -1;
        AwsError? refusal = null;
        for (var n = 0; n < TxAttempts; n++)
        {
            refusal = await FidelityContext.CaptureError(() => single.TransactWriteItemsAsync(
                new TransactWriteItemsRequest { TransactItems = Pair(table, n, Payload) }));
            if (refusal is not null)
            {
                refusedN = n;
                break;
            }

            committed.Add(n);
        }

        Ensure(
            refusal is not null,
            $"all {TxAttempts} transactions of two ~190 KB puts were accepted under a one-unit " +
            "write ceiling");
        Ensure(
            refusal.CodeAndMessage() == ("ThrottlingException", CeilingMessage),
            $"the over-ceiling transaction was refused with {Py.Repr(refusal.CodeAndMessage())}");
        var cancelled = refusal.BotoReasons();
        Ensure(cancelled is null, $"the throttled transaction carried CancellationReasons {Py.Repr(cancelled)}");
        var reasons = ((refusal.Exception as ThrottlingException)?.ThrottlingReasons ?? [])
            .Select(r => (r.Reason, r.Resource)).ToList();
        Ensure(
            reasons.SequenceEqual([("TableWriteMaxOnDemandThroughputExceeded", tableArn)]),
            $"throttlingReasons were {Py.Repr(reasons.Select(r => r.Reason).ToList())} with " +
            $"{reasons.Count(r => r.Resource == tableArn)} of {reasons.Count} naming this table");

        var half = await StoredOf(ddb, table, refusedN);
        Ensure(half.Count == 0, $"the refused transaction stored {Py.Repr(half)}");
        var torn = new List<int>();
        foreach (var n in committed)
        {
            if ((await StoredOf(ddb, table, n)).Count != 2)
            {
                torn.Add(n);
            }
        }

        Ensure(torn.Count == 0, $"accepted transactions {Py.Repr(torn)} are missing a put");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, OnDemandThroughput = new OnDemandThroughput { MaxWriteRequestUnits = -1 } });
        var lifted = (await Active(ddb, table, ctx)).OnDemandThroughput?.MaxWriteRequestUnits;
        Ensure(lifted == -1, $"after removing the ceiling the table reports {Py.Repr(lifted)}, expected -1");

        // The removed ceiling may take a moment to reach the write path; retry only its throttle.
        var resent = false;
        var pause = 2.0;
        for (var i = 0; i < 8; i++)
        {
            var error = await FidelityContext.CaptureError(() => single.TransactWriteItemsAsync(
                new TransactWriteItemsRequest { TransactItems = Pair(table, refusedN, Payload) }));
            if (error is null)
            {
                resent = true;
                break;
            }

            if (error.Code != "ThrottlingException")
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 16.0);
        }

        Ensure(resent, "the refused transaction was still throttled after the write ceiling was removed");
        var stored = await StoredOf(ddb, table, refusedN);
        Ensure(stored.Count == 2, $"the resent transaction stored only {Py.Repr(stored)}");
    }

    private static Task<TableDescription> Active(IAmazonDynamoDB ddb, string table, FidelityContext ctx) =>
        ddb.AwaitTableActive(table, Math.Max(5.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)), intervalSeconds: 2);

    private static List<TransactWriteItem> Pair(string table, int n, string body) =>
    [
        .. Keys(n).Select(key => new TransactWriteItem
        {
            Put = new Put { TableName = table, Item = Item(("pk", S(key)), ("body", S(body))) },
        }),
    ];

    private static string[] Keys(int n) => [$"left-{n:00}", $"right-{n:00}"];

    /// <summary>Which of transaction <paramref name="n"/>'s two items a consistent read finds.</summary>
    private static async Task<List<string>> StoredOf(IAmazonDynamoDB ddb, string table, int n)
    {
        var found = new List<string>();
        foreach (var key in Keys(n))
        {
            if (await Has(ddb, table, key))
            {
                found.Add(key);
            }
        }

        return found;
    }

    private static async Task<bool> Has(IAmazonDynamoDB ddb, string table, string key) =>
        (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = Item(("pk", S(key))),
            ConsistentRead = true,
            ProjectionExpression = "pk",
        })).Item is not null;
}
