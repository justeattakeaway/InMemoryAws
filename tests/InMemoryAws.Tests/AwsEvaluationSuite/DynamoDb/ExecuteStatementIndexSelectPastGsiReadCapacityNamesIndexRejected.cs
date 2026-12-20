// Translated from behavioral/dynamodb/check_execute_statement_index_select_past_gsi_read_capacity_names_index_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-statement-index-select-past-gsi-read-capacity-names-index-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteStatementIndexSelectPastGsiReadCapacityNamesIndexRejected
{
    private const string Check = "execute-statement-index-select-past-gsi-read-capacity-names-index-rejected";
    private const string Index = "by-group";
    // About 370 KB, projected whole into the index.
    private static readonly string Cargo = new('q', 378_000);
    private const int IndexReadCap = 20;
    private const string IndexThrottleText =
        "The level of configured provisioned throughput for one or more global secondary indexes " +
        "of the table was exceeded. Consider increasing your provisioning level for the " +
        "under-provisioned global secondary indexes with the UpdateTable API";

    /// <summary>
    /// PartiQL SELECTs on a 1-RCU global secondary index are refused once past its read capacity,
    /// naming the index's own read limit, while a read of the same item on the base table still answers.
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so a 1-RCU index serves every ~93-unit SELECT")]
    [DisplayName("dynamodb.execute-statement-index-select-past-gsi-read-capacity-names-index-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // No SDK retries: a refusal reaches the check as sent.
        var once = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-esgsi-");
        ProvisionedThroughput Unit() => new() { ReadCapacityUnits = 1, WriteCapacityUnits = 1 };

        var made = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("grp", ScalarAttributeType.S)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("grp", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                    ProvisionedThroughput = Unit(),
                },
            ],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = Unit(),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        var indexArn = $"{made.TableDescription.TableArn}/index/{Index}";
        await UntilActive(ddb, table, Budget(ctx, 300.0));

        await ddb.PutItemAsync(table, Item(("pk", S("small")), ("grp", S("g-small")), ("cargo", S("s"))));
        await ddb.PutItemAsync(table, Item(("pk", S("large")), ("grp", S("g-large")), ("cargo", S(Cargo))));

        // Legal neighbour: an index SELECT of a small item answers once the index holds it.
        var stop = FidelityTime.UtcNow + TimeSpan.FromSeconds(Budget(ctx, 30.0));
        var small = await IndexRows(once, table, "g-small");
        while (small.Count == 0 && FidelityTime.UtcNow < stop)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            small = await IndexRows(once, table, "g-small");
        }

        Ensure(
            Py.Equal(small, new[] { Item(("pk", S("small")), ("cargo", S("s"))) }),
            $"the index SELECT of the small item returned {Py.Repr(small)}");

        var want = new[] { Item(("pk", S("large")), ("cargo", S(Cargo))) };
        AwsError? refusal = null;
        // Wait until the index holds the large item; a read there may already be the refusal.
        stop = FidelityTime.UtcNow + TimeSpan.FromSeconds(Budget(ctx, 30.0));
        while (true)
        {
            var (rows, error) = await FidelityContext.Capture(() => IndexRows(once, table, "g-large"));
            if (error is not null)
            {
                refusal = error;
                break;
            }

            if (rows!.Count > 0)
            {
                Ensure(Py.Equal(rows, want), $"index SELECT of the large item returned {rows.Count} row(s), not the stored item");
                break;
            }

            if (FidelityTime.UtcNow > stop)
            {
                throw Fail("the index SELECT of the large item stayed empty for 30s after PutItem");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        // Once visible, every index read returns the stored item or is the refusal.
        for (var i = 0; i < IndexReadCap; i++)
        {
            if (refusal is not null)
            {
                break;
            }

            var (rows, error) = await FidelityContext.Capture(() => IndexRows(once, table, "g-large"));
            if (error is not null)
            {
                refusal = error;
                break;
            }

            Ensure(Py.Equal(rows, want), $"index SELECT of the large item returned {rows!.Count} row(s), not the stored item");
        }

        Ensure(refusal is not null, $"{IndexReadCap} index SELECTs of a ~370 KB item all answered on a 1-RCU index");
        var got = refusal.CodeAndMessage();
        Ensure(
            got == ("ProvisionedThroughputExceededException", IndexThrottleText),
            $"the over-capacity index SELECT was refused with {Py.Repr(got)}");
        var reasons = ((refusal.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons ?? [])
            .Select(r => (r.Reason, r.Resource == indexArn)).ToList();
        Ensure(
            reasons.SequenceEqual([("IndexReadProvisionedThroughputExceeded", true)]),
            $"ThrottlingReasons were {Py.Repr(reasons)} as (reason, names the index); expected one " +
            "IndexReadProvisionedThroughputExceeded entry for the index");

        // The base table's read capacity is its own: the same item still reads there.
        var baseItem = await once.ConsistentItem(table, Item(("pk", S("large"))));
        Ensure(
            Py.Equal(baseItem, Item(("pk", S("large")), ("grp", S("g-large")), ("cargo", S(Cargo)))),
            $"the base-table read after the index refusal returned {Py.Repr(Sorted(baseItem?.Keys))}");
    }

    private static double Budget(FidelityContext ctx, double want) => Math.Max(10.0, Math.Min(want, ctx.TimeLeftSeconds - 30.0));

    /// <summary>Poll until the table and its index are both ACTIVE.</summary>
    private static async Task UntilActive(IAmazonDynamoDB ddb, string table, double budgetS)
    {
        var stop = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetS);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            List<string> states = [desc.TableStatus.Value, .. (desc.GlobalSecondaryIndexes ?? []).Select(g => g.IndexStatus.Value)];
            if (states.SequenceEqual(["ACTIVE", "ACTIVE"]))
            {
                return;
            }

            if (FidelityTime.UtcNow > stop)
            {
                throw Fail($"table and index states were {Py.Repr(states)} after {budgetS:F0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task<List<Dictionary<string, AttributeValue>>> IndexRows(IAmazonDynamoDB client, string table, string group) =>
        (await client.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"SELECT pk, cargo FROM \"{table}\".\"{Index}\" WHERE grp = ?",
            Parameters = [S(group)],
        })).Items;
}
