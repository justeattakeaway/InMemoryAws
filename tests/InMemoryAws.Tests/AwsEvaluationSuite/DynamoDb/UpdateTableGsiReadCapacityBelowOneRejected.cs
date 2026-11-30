// Translated from behavioral/dynamodb/check_update_table_gsi_read_capacity_below_one_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-gsi-read-capacity-below-one-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableGsiReadCapacityBelowOneRejected
{
    private const string Check = "update-table-gsi-read-capacity-below-one-rejected";
    private const string Index = "by-region";

    // The SDK's analyzers refuse a literal 0.
    private static readonly long ZeroUnits = 0;

    /// <summary>DescribeTable's Table once the table and every global index are ACTIVE; raises on budget.</summary>
    private static async Task<TableDescription> Settled(IAmazonDynamoDB ddb, string table, double budgetSeconds = 420.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            var states = (desc.GlobalSecondaryIndexes ?? []).Select(g => g.IndexStatus?.Value).ToList();
            if (desc.TableStatus?.Value == "ACTIVE" && states.All(s => s == "ACTIVE"))
            {
                return desc;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table {Py.Repr(desc.TableStatus)} with index states {Py.Repr(states)} after {budgetSeconds:0.0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>(read, write) units of the check's global index in a DescribeTable Table.</summary>
    private static (long?, long?) IndexUnits(TableDescription desc)
    {
        var found = (desc.GlobalSecondaryIndexes ?? []).Where(g => g.IndexName == Index).ToList();
        Ensure(found.Count == 1, $"expected one index named {Py.Repr(Index)}, table lists {Py.Repr(found.Select(g => g.IndexName))}");
        var pt = found[0].ProvisionedThroughput;
        return (pt.ReadCapacityUnits, pt.WriteCapacityUnits);
    }

    /// <summary>Delete <paramref name="table"/> once it can be deleted and wait until DynamoDB reports it gone.</summary>
    private static async Task Drop(IAmazonDynamoDB ddb, string table)
    {
        try
        {
            await Settled(ddb, table);
            await ddb.DeleteTableAsync(table);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>
    /// UpdateTable refuses a global index update with ReadCapacityUnits 0 and leaves the index's
    /// throughput as it was, while the same update with ReadCapacityUnits 1 is applied to the index.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-gsi-read-capacity-below-one-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-gsircu-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("order", ScalarAttributeType.S), new("region", ScalarAttributeType.S)],
            KeySchema = [new("order", KeyType.HASH)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new("region", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                    ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 2, WriteCapacityUnits = 1 },
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Drop(ddb, table));
        var before = IndexUnits(await Settled(ddb, table));
        Ensure(before == (2, 1), $"the new index reads back (read, write) units {Py.Repr(before)}");

        Task<UpdateTableResponse> Update(long readUnits) => ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = table,
            GlobalSecondaryIndexUpdates =
            [
                new GlobalSecondaryIndexUpdate
                {
                    Update = new UpdateGlobalSecondaryIndexAction
                    {
                        IndexName = Index,
                        ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = readUnits, WriteCapacityUnits = 1 },
                    },
                },
            ],
        });

        var got = await DynamoDbTableChecks.RefusalOf(() => Update(ZeroUnits),
            answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value '0' at "
            + "'globalSecondaryIndexUpdates.1.member.update.provisionedThroughput.readCapacityUnits' "
            + "failed to satisfy constraint: Member must have value greater than or equal to 1"),
            $"an index update to ReadCapacityUnits 0 was answered with {Py.Repr(got)}");
        var kept = IndexUnits(await Settled(ddb, table));
        Ensure(kept == (2, 1), $"after the refused update the index reads back units {Py.Repr(kept)}");

        await Update(1);
        // The change applies in the background; poll until it is visible and the index is ACTIVE.
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(420.0);
        (long?, long?) after;
        while (true)
        {
            after = IndexUnits(await Settled(ddb, table));
            if (after == (1, 1) || FidelityTime.UtcNow > deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }

        Ensure(after == (1, 1), $"after the accepted update the index reads back units {Py.Repr(after)}");
    }
}
