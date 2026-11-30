// Translated from behavioral/dynamodb/check_partiql_insert_over_one_wcu_throttled_until_on_demand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-insert-over-one-wcu-throttled-until-on-demand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlInsertOverOneWcuThrottledUntilOnDemandRejected
{
    private const string Check = "partiql-insert-over-one-wcu-throttled-until-on-demand-rejected";

    // About 342 write units per item: far past what one write unit a second and its banked burst cover.
    private const int BodyChars = 350_000;

    // The burst stops at the first refusal; this only caps it if none ever comes.
    private const int MaxHeavyWrites = 12;

    private static Task<ExecuteStatementResponse> Insert(IAmazonDynamoDB ddb, string table, string pk, string body) =>
        ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"INSERT INTO \"{table}\" VALUE {{'pk': ?, 'body': ?}}",
            Parameters = [S(pk), S(body)],
        });

    /// <summary>Poll DescribeTable until the table is ACTIVE under the <paramref name="billing"/> mode.</summary>
    private static async Task<TableDescription> WaitTable(IAmazonDynamoDB ddb, string table, string billing, double budgetSeconds)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var seen = (await ddb.DescribeTableAsync(table)).Table;
            var mode = seen.BillingModeSummary?.BillingMode?.Value ?? "PROVISIONED";
            if (seen.TableStatus?.Value == "ACTIVE" && mode == billing)
            {
                return seen;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table never reached ACTIVE/{billing} in {budgetSeconds:0}s; last status "
                    + $"{Py.Repr(seen.TableStatus)}, billing {Py.Repr(mode)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Delete the table and wait until DescribeTable no longer finds it.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string table, double budgetSeconds)
    {
        try
        {
            await ddb.DeleteTableAsync(table);
        }
        catch (ResourceNotFoundException)
        {
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            try
            {
                await ddb.DescribeTableAsync(table);
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table still present {budgetSeconds:0}s after DeleteTable");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static double Budget(FidelityContext ctx, double cap) => Math.Max(10.0, Math.Min(cap, ctx.TimeLeftSeconds - 30.0));

    /// <summary>
    /// A PartiQL INSERT past a 1-WCU table's capacity is refused with ProvisionedThroughputExceeded,
    /// naming the table's write limit and storing nothing; once the table is on demand it succeeds.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_ExecuteStatement.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/bp-switching-capacity-modes.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so large INSERTs against a 1-WCU table are never throttled")]
    [DisplayName("dynamodb.partiql-insert-over-one-wcu-throttled-until-on-demand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // No SDK retries on the writes, so the first refusal reaches the check as it was sent.
        var writer = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-pq-thr-");

        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new("pk", KeyType.HASH)],
            AttributeDefinitions = [new("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table, Budget(ctx, 120.0)));
        var tableArn = created.TableDescription.TableArn;
        await WaitTable(ddb, table, "PROVISIONED", Budget(ctx, 180.0));

        // Positive control: a small INSERT on the same table is accepted and readable.
        await Insert(writer, table, "small", "s");
        var small = await ddb.ConsistentItem(table, Item(("pk", S("small"))));
        Ensure(small is not null && small.TryGetValue("body", out var smallBody) && Py.Equal(smallBody, S("s")),
            $"the small control INSERT was not readable back: {Py.Repr(small)}");

        var body = new string('b', BodyChars);
        var accepted = new List<string>();
        (string Pk, AwsError Error)? refusal = null;
        for (var i = 0; i < MaxHeavyWrites; i++)
        {
            var pk = $"heavy-{i}";
            var error = await FidelityContext.CaptureError(() => Insert(writer, table, pk, body));
            if (error is not null)
            {
                refusal = (pk, error);
                break;
            }

            accepted.Add(pk);
        }

        Ensure(refusal is not null,
            $"{MaxHeavyWrites} back-to-back ~{BodyChars / 1024} KB INSERTs on a 1-WCU table "
            + "were all accepted; provisioned write capacity is not enforced");
        var (refusedPk, response) = refusal.Value;
        var got = response.CodeAndMessage();
        (string?, string?) want = (
            "ProvisionedThroughputExceededException",
            "The level of configured provisioned throughput for the table was exceeded. "
            + "Consider increasing your provisioning level with the UpdateTable API.");
        Ensure(got == want, $"the over-capacity INSERT was refused with {Py.Repr(got)}");
        Ensure((int)response.StatusCode == 400, $"the throttle answered HTTP {(int)response.StatusCode}");
        var reasons = ((response.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons ?? [])
            .Select(r => new Dictionary<string, object?> { ["reason"] = r.Reason, ["resource"] = r.Resource })
            .ToList();
        var wantReasons = new List<Dictionary<string, object?>>
        {
            new() { ["reason"] = "TableWriteProvisionedThroughputExceeded", ["resource"] = tableArn },
        };
        Ensure(Py.Equal(reasons, wantReasons),
            $"ThrottlingReasons were {Py.Repr(reasons)}; expected one TableWriteProvisionedThroughputExceeded "
            + "entry naming the table's own ARN");

        // The refused item was not stored.
        var absent = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = Item(("pk", S(refusedPk))),
            ConsistentRead = true,
            ProjectionExpression = "pk",
        });
        Ensure(absent.Item is not { Count: > 0 }, $"the throttled INSERT's item exists: {Py.Repr(absent.Item)}");

        // Restore: on demand, the identical statement is accepted and its item reads back whole.
        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, BillingMode = BillingMode.PAY_PER_REQUEST });
        await WaitTable(ddb, table, "PAY_PER_REQUEST", Budget(ctx, 600.0));
        await Insert(writer, table, refusedPk, body);
        var stored = await ddb.ConsistentItem(table, Item(("pk", S(refusedPk))));
        var storedBody = stored is not null && stored.TryGetValue("body", out var b) ? b.S : null;
        Ensure(storedBody == body,
            "after the switch to on demand the retried INSERT stored a body of "
            + $"{(storedBody is null ? "None" : storedBody.Length.ToString(System.Globalization.CultureInfo.InvariantCulture))} chars, expected {body.Length}");

        // Every INSERT accepted before the refusal holds its item; nothing else was written.
        var keys = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.ScanAsync(new ScanRequest
            {
                TableName = table,
                ProjectionExpression = "pk",
                ConsistentRead = true,
                ExclusiveStartKey = start,
            });
            keys.UnionWith((page.Items ?? []).Select(item => item["pk"].S));
            start = page.LastEvaluatedKey is { Count: > 0 } last ? last : null;
        }
        while (start is not null);

        var wantKeys = new HashSet<string>(["small", refusedPk, .. accepted], StringComparer.Ordinal);
        Ensure(keys.SetEquals(wantKeys),
            $"the table holds keys {Py.Repr(DynamoDbItemChecks.Sorted(keys))}, expected the control, the {accepted.Count} accepted "
            + "heavy INSERTs and the retried one");
    }
}
