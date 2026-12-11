// Translated from behavioral/dynamodb/check_restored_backup_secondary_indexes_serve_the_backed_up_items.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.restored-backup-secondary-indexes-serve-the-backed-up-items</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoredBackupSecondaryIndexesServeTheBackedUpItems
{
    private const string Check = "restored-backup-secondary-indexes-serve-the-backed-up-items";
    private const double RestoreBudgetSeconds = 1500;

    private static readonly (string Acct, string Month, string Colour, string Rank)[] Items =
    [
        ("acct-1", "2024-01", "red", "07"),
        ("acct-1", "2024-02", "blue", "03"),
        ("acct-1", "2024-03", "red", "11"),
        ("acct-2", "2024-01", "green", "05"),
        ("acct-2", "2024-04", "red", "01"),
    ];

    /// <summary>
    /// A table restored from an on-demand backup carries its local and global secondary indexes
    /// with their entries: querying each index on the restored table returns the backed-up items
    /// in the index's own sort order.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.restored-backup-secondary-indexes-serve-the-backed-up-items")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [Category(ApplyDefaultCategoryAttribute.TimeBasedCategoryName)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var source = FidelityContext.UniqueName("sim2real-ddbrsi-src-");
        var target = FidelityContext.UniqueName("sim2real-ddbrsi-dst-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = source,
            AttributeDefinitions = [.. new[] { "acct", "month", "colour", "rank" }.Select(n => new AttributeDefinition(n, ScalarAttributeType.S))],
            KeySchema = [new KeySchemaElement("acct", KeyType.HASH), new KeySchemaElement("month", KeyType.RANGE)],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = "by-rank",
                    KeySchema = [new KeySchemaElement("acct", KeyType.HASH), new KeySchemaElement("rank", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = "by-colour",
                    KeySchema = [new KeySchemaElement("colour", KeyType.HASH), new KeySchemaElement("month", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Drop(ddb, source));
        await ddb.WaitForTableExists(source, delaySeconds: 2, maxAttempts: 90);
        foreach (var (acct, month, colour, rank) in Items)
        {
            await ddb.PutItemAsync(source, Item(("acct", S(acct)), ("month", S(month)), ("colour", S(colour)), ("rank", S(rank))));
        }

        // fixed-wait: an on-demand backup is guaranteed to hold only what was committed at least
        // one minute before its request, so the request waits that minute out.
        await FidelityTime.Delay(TimeSpan.FromSeconds(65));
        var backup = await ddb.CreateBackupAsync(new CreateBackupRequest { TableName = source, BackupName = FidelityContext.UniqueName("sim2real-ddbrsi-") });
        var arn = backup.BackupDetails.BackupArn;
        ctx.OnCleanup(() => DropBackup(ddb, arn));
        var arnShape = new Regex($@"^arn:aws[a-z-]*:dynamodb:[a-z0-9-]+:\d{{12}}:table/{Regex.Escape(source)}/backup/.+$");
        Ensure(arnShape.IsMatch(arn), $"CreateBackup answered a {arn.Length}-character ARN not shaped as a backup of the source");
        await Poll(
            async () => (await ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = arn })).BackupDescription.BackupDetails,
            d => d.BackupStatus == BackupStatus.AVAILABLE,
            ctx,
            "the backup");

        await ddb.RestoreTableFromBackupAsync(new RestoreTableFromBackupRequest { TargetTableName = target, BackupArn = arn });
        ctx.OnCleanup(() => Drop(ddb, target));
        var restored = await Poll(
            async () => (await ddb.DescribeTableAsync(target)).Table,
            t => t.TableStatus == TableStatus.ACTIVE && (t.GlobalSecondaryIndexes ?? []).All(g => g.IndexStatus == IndexStatus.ACTIVE),
            ctx,
            "the restored table");
        var lsis = (restored.LocalSecondaryIndexes ?? []).Select(i => i.IndexName).ToList();
        var gsis = (restored.GlobalSecondaryIndexes ?? []).Select(i => i.IndexName).ToList();
        Ensure(
            lsis.SequenceEqual(["by-rank"]) && gsis.SequenceEqual(["by-colour"]),
            $"the restored table has LSIs {Py.Repr(lsis)} and GSIs {Py.Repr(gsis)}");

        // The local index orders acct-1 by rank ("03" < "07" < "11"), not by month.
        var byRank = await QueryKeys(ddb, target, "by-rank", "acct = :a", Item((":a", S("acct-1"))), consistent: true);
        Ensure(
            byRank.SequenceEqual([("acct-1", "2024-02"), ("acct-1", "2024-01"), ("acct-1", "2024-03")]),
            $"the restored local index answered {Py.Repr(byRank)}");

        // Global index reads are eventually consistent, so they are polled until they converge.
        List<(string, string)> wantRed = [("acct-1", "2024-01"), ("acct-1", "2024-03"), ("acct-2", "2024-04")];
        var red = await Poll(
            () => QueryKeys(ddb, target, "by-colour", "colour = :c", Item((":c", S("red"))), consistent: false),
            keys => keys.SequenceEqual(wantRed),
            ctx,
            "the restored global index");
        Ensure(red.SequenceEqual(wantRed), $"the restored global index answered {Py.Repr(red)}");
        var green = await QueryKeys(ddb, target, "by-colour", "colour = :c", Item((":c", S("green"))), consistent: false);
        Ensure(green.SequenceEqual([("acct-2", "2024-01")]), $"the restored global index answered green {Py.Repr(green)}");
    }

    /// <summary>Delete the table once it can be deleted; an absent table is already gone.</summary>
    private static async Task Drop(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            var status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
            if (status is "CREATING" or "UPDATING")
            {
                await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 25);
            }

            if (status != "DELETING")
            {
                await ddb.DeleteTableAsync(name);
            }
        }
        catch (ResourceNotFoundException)
        {
        }
    }

    private static async Task DropBackup(IAmazonDynamoDB ddb, string arn)
    {
        try
        {
            await ddb.DeleteBackupAsync(new DeleteBackupRequest { BackupArn = arn });
        }
        catch (BackupNotFoundException)
        {
        }
    }

    /// <summary>Read until <paramref name="done"/> holds, bounded by the declared budget and what the check has left.</summary>
    private static async Task<T> Poll<T>(Func<Task<T>> read, Func<T, bool> done, FidelityContext ctx, string what)
    {
        var left = ctx.TimeLeftSeconds;
        var budget = left != 0 ? Math.Min(RestoreBudgetSeconds, left - 90) : RestoreBudgetSeconds;
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                var text = Py.Repr(value);
                throw Fail($"{what} did not settle; last read {Py.Repr(text[..Math.Min(300, text.Length)])}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task<List<(string, string)>> QueryKeys(
        IAmazonDynamoDB ddb, string table, string index, string cond, Dictionary<string, AttributeValue> values, bool consistent)
    {
        var keys = new List<(string, string)>();
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = index,
                KeyConditionExpression = cond,
                ExpressionAttributeValues = values,
                ConsistentRead = consistent,
                ExclusiveStartKey = start,
            });
            keys.AddRange((page.Items ?? []).Select(i => (i["acct"].S, i["month"].S)));
            start = page.LastEvaluatedKey is { Count: > 0 } last ? last : null;
        }
        while (start is not null);

        return keys;
    }
}
