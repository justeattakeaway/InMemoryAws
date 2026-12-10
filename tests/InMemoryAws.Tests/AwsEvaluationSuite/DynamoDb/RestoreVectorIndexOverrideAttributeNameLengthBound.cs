// Translated from behavioral/dynamodb/check_restore_vector_index_override_attribute_name_length_bound.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.restore-vector-index-override-attribute-name-length-bound</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreVectorIndexOverrideAttributeNameLengthBound
{
    private const string Check = "restore-vector-index-override-attribute-name-length-bound";

    /// <summary>A restore of a small table, then the backfill of its vector index, both run for minutes.</summary>
    private const double RestoreBudgetSeconds = 1500;

    private const string Index = "nearby";

    private static List<AttributeValue> Query() => [N("0.5"), N("-0.25"), N("1")];

    /// <summary>
    /// A restore's vector index override takes a vector attribute name of up to 255 characters:
    /// one of 256 is refused and creates no table, while 255 restores a table whose index finds
    /// the backed-up item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.restore-vector-index-override-attribute-name-length-bound")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check waits for each step until time_left() - 120 s, which under the runner's 60-second emulator budget is already past, so it gives up while the source table is still CREATING (DynamoDbTransitionDelay, 2 s); with a longer budget it passes")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var source = FidelityContext.UniqueName("sim2real-behav-ddbvo-src-");
        var target = FidelityContext.UniqueName("sim2real-behav-ddbvo-dst-");
        var attr = new string('v', 255);

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = source,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            VectorIndexes = [VectorIndexOf(attr)],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, source));
        await Until(ctx, () => IndexActive(ddb, source), "the source table's vector index going ACTIVE");
        await ddb.PutItemAsync(source, Item(("id", S("doc-1")), (attr, L([.. Query()]))));

        // A new table refuses CreateBackup until its backup capability reports ENABLED.
        await Until(
            ctx,
            async () => (await ddb.DescribeContinuousBackupsAsync(new DescribeContinuousBackupsRequest { TableName = source }))
                .ContinuousBackupsDescription.ContinuousBackupsStatus == ContinuousBackupsStatus.ENABLED ? new object() : null,
            "backups becoming available on the source table");

        var backup = await ddb.CreateBackupAsync(new CreateBackupRequest { TableName = source, BackupName = FidelityContext.UniqueName("sim2real-behav-ddbvo-") });
        var backupArn = backup.BackupDetails.BackupArn;
        ctx.OnCleanup(() => DropBackup(ddb, backupArn));
        await Until(
            ctx,
            async () => (await ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = backupArn }))
                .BackupDescription.BackupDetails.BackupStatus == BackupStatus.AVAILABLE ? new object() : null,
            "the backup becoming AVAILABLE");

        var tooLong = new string('v', 256);
        var got = await Error(() => ddb.RestoreTableFromBackupAsync(new RestoreTableFromBackupRequest
        {
            TargetTableName = target,
            BackupArn = backupArn,
            VectorIndexOverride = [VectorIndexOf(tooLong)],
        }));
        Ensure(
            got == (
                "ValidationException",
                $"1 validation error detected: Value '{tooLong}' at " +
                "'vectorIndexOverride.1.member.vectorAttribute.attributeName' failed to satisfy " +
                "constraint: Member must have length less than or equal to 255"),
            $"a 256-character override gave {Py.Repr(got)}");
        var (code, message) = await Error(() => ddb.DescribeTableAsync(target));
        Ensure(
            code == "ResourceNotFoundException" && message is not null && message.Contains(target, StringComparison.Ordinal),
            $"the refused restore left the target table readable: {Py.Repr(code)}, {Py.Repr(message)}");

        var restored = await ddb.RestoreTableFromBackupAsync(new RestoreTableFromBackupRequest
        {
            TargetTableName = target,
            BackupArn = backupArn,
            VectorIndexOverride = [VectorIndexOf(attr)],
        });
        ctx.OnCleanup(() => DropTable(ddb, target));
        Ensure(restored.TableDescription.TableName == target, $"the restore answered for {Py.Repr(restored.TableDescription.TableName)}");

        var table = await Until(ctx, () => IndexActive(ddb, target), "the restored vector index going ACTIVE");
        var names = table.VectorIndexes.Select(i => i.VectorAttribute.AttributeName).ToList();
        Ensure(names.SequenceEqual([attr]), $"restored vector attributes have lengths {Py.Repr(names.Select(n => n.Length).ToList())}");

        var item = (await ddb.GetItemAsync(new GetItemRequest { TableName = target, Key = Item(("id", S("doc-1"))), ConsistentRead = true })).Item;
        Ensure(
            item is not null && item.TryGetValue(attr, out var vector) && Py.Equal(vector, L([.. Query()])),
            $"the restored item holds {Py.Repr((item ?? []).Keys.Select(k => k.Length).OrderBy(n => n).ToList())}-length names");

        var hits = await Until(
            ctx,
            async () =>
            {
                var found = (await ddb.SearchVectorsAsync(new SearchVectorsRequest
                {
                    TableName = target,
                    IndexName = Index,
                    SearchVector = Query(),
                    TopK = 1,
                })).SearchResults;
                return found is { Count: > 0 } ? found : null;
            },
            "the restored index returning the backed-up item");
        Ensure(
            Py.Equal(hits.Select(h => h.Item).ToList(), new List<Dictionary<string, AttributeValue>> { Item(("id", S("doc-1"))) }),
            $"the restored index returned {Py.Repr(hits.Select(h => h.Item).ToList())}");
    }

    private static VectorIndex VectorIndexOf(string attr) => new()
    {
        IndexName = Index,
        VectorAttribute = new VectorAttributeDefinition { AttributeName = attr },
        Dimensions = 3,
        DistanceFunction = "EUCLIDEAN",
        Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
    };

    /// <summary>The (code, message) the call is refused with; an unexpected success raises.</summary>
    private static async Task<(string?, string?)> Error<T>(Func<Task<T>> call)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(call);
        if (error is null)
        {
            throw Fail($"expected a refusal, but the call succeeded: {Py.Repr(result)}");
        }

        return (error.Code, error.Message);
    }

    /// <summary>Re-read until <paramref name="read"/> answers, backing off from 2 s, inside the declared budget.</summary>
    private static async Task<T> Until<T>(FidelityContext ctx, Func<Task<T?>> read, string what)
        where T : class
    {
        var deadline = Math.Min(RestoreBudgetSeconds, ctx.TimeLeftSeconds - 120);
        var clock = FidelityTime.StartNew();
        var pause = 2.0;
        while (true)
        {
            if (await read() is { } got)
            {
                return got;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what} did not happen within the budget");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 30.0);
        }
    }

    private static async Task<TableDescription?> IndexActive(IAmazonDynamoDB ddb, string table)
    {
        var t = (await ddb.DescribeTableAsync(table)).Table;
        var idx = t.VectorIndexes ?? [];
        return t.TableStatus == TableStatus.ACTIVE && idx.Count > 0 && idx.All(i => i.IndexStatus == IndexStatus.ACTIVE) ? t : null;
    }

    /// <summary>Delete the table once it accepts a delete, and wait until it is gone.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string table)
    {
        try
        {
            await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 125);
            await ddb.DeleteTableAsync(table);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 90);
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
}
