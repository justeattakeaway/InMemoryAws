// Translated from behavioral/dynamodb/check_restore_from_backup_empty_local_index_override_omits_the_index.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbRestoreChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTableChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.restore-from-backup-empty-local-index-override-omits-the-index</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreFromBackupEmptyLocalIndexOverrideOmitsTheIndex
{
    private const string Check = "restore-from-backup-empty-local-index-override-omits-the-index";
    private const double BudgetS = 1500;
    private const string Index = "by-rank";
    private static readonly (string Pk, string Sk, string Rank)[] Rows = [("lane", "a", "30"), ("lane", "b", "10"), ("lane", "c", "20")];

    /// <summary>
    /// A backup restored with an empty LocalSecondaryIndexOverride yields a table with no local
    /// index: the backed-up items are all served by the base table, and a Query on the omitted
    /// index is refused while the source table still serves it in rank order.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.restore-from-backup-empty-local-index-override-omits-the-index")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var source = FidelityContext.UniqueName("sim2real-lsio-src-");
        var target = FidelityContext.UniqueName("sim2real-lsio-dst-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = source,
            AttributeDefinitions =
            [
                new AttributeDefinition("pk", ScalarAttributeType.S),
                new AttributeDefinition("sk", ScalarAttributeType.S),
                new AttributeDefinition("rank", ScalarAttributeType.N),
            ],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("rank", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTableOnceRestored(ctx, ddb, source));
        await Poll(ctx, () => Status(ddb, source), s => s == "ACTIVE", "source ACTIVE", 300);
        foreach (var (pk, sk, rank) in Rows)
        {
            await ddb.PutItemAsync(source, Item(("pk", S(pk)), ("sk", S(sk)), ("rank", N(rank))));
        }

        var order = await Ranked(ddb, source);
        Ensure(order.SequenceEqual(["b", "c", "a"]), $"the source's local index served sort keys {Py.Repr(order)}, expected rank order");
        var arn = (await ddb.CreateBackupRetrying(source, FidelityContext.UniqueName("sim2real-lsio-bk-"), pause: attempt => Math.Pow(2, Math.Min(attempt, 4)))).BackupArn;
        ctx.OnCleanup(DropBackup(ddb, arn));
        await Poll(ctx, () => ddb.BackupStatus(arn), s => s == "AVAILABLE", "backup AVAILABLE", 600);
        await ddb.RestoreTableFromBackupAsync(new RestoreTableFromBackupRequest
        {
            TargetTableName = target,
            BackupArn = arn,
            LocalSecondaryIndexOverride = [],
        });
        ctx.OnCleanup(DropTableOnceRestored(ctx, ddb, target));
        await Poll(ctx, () => Status(ddb, target), s => s == "ACTIVE", "restored table ACTIVE", BudgetS);

        var table = (await ddb.DescribeTableAsync(target)).Table;
        Ensure(
            table.LocalSecondaryIndexes is null,
            $"the restored table still lists local indexes {Py.Repr(table.LocalSecondaryIndexes?.Select(i => i.IndexName).ToList())}");
        var keys = table.KeySchema.Select(k => (k.AttributeName, k.KeyType.Value)).ToList();
        Ensure(keys.SequenceEqual([("pk", "HASH"), ("sk", "RANGE")]), $"the restored key schema is {Py.Repr(keys)}");
        var served = (await QueryAll(ddb, new QueryRequest
        {
            TableName = target,
            ConsistentRead = true,
            KeyConditionExpression = "pk = :p",
            ExpressionAttributeValues = Item((":p", S("lane"))),
        })).Select(i => (i["sk"].S, i["rank"].N)).ToList();
        Ensure(
            served.SequenceEqual([("a", "30"), ("b", "10"), ("c", "20")]),
            $"the restored base table served {Py.Repr(served)}, expected every backed-up item in sort-key order");
        var got = (await Refusal(
            () => ddb.QueryAsync(new QueryRequest
            {
                TableName = target,
                IndexName = Index,
                KeyConditionExpression = "pk = :p",
                ExpressionAttributeValues = Item((":p", S("lane"))),
            }),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            got == ("ValidationException", $"The table does not have the specified index: {Index}"),
            $"a Query on the omitted index answered {Py.Repr(got)}");
        var again = await Ranked(ddb, source);
        Ensure(again.SequenceEqual(["b", "c", "a"]), $"after the restore the source's local index served {Py.Repr(again)}");
    }

    private static async Task<List<string>> Ranked(IAmazonDynamoDB ddb, string table) =>
        [.. (await QueryAll(ddb, new QueryRequest
        {
            TableName = table,
            IndexName = Index,
            ConsistentRead = true,
            KeyConditionExpression = "pk = :p",
            ExpressionAttributeValues = Item((":p", S("lane"))),
        })).Select(i => i["sk"].S)];

    private static async Task<List<Dictionary<string, AttributeValue>>> QueryAll(IAmazonDynamoDB ddb, QueryRequest request)
    {
        var items = new List<Dictionary<string, AttributeValue>>();
        while (true)
        {
            var page = await ddb.QueryAsync(request);
            items.AddRange(page.Items);
            if (page.LastEvaluatedKey is not { Count: > 0 })
            {
                return items;
            }

            request.ExclusiveStartKey = page.LastEvaluatedKey;
        }
    }
}
