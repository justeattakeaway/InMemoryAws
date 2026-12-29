// Translated from behavioral/dynamodb/check_create_table_settings_replication_enabled_reads_back_until_update_disables_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-settings-replication-enabled-reads-back-until-update-disables-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableSettingsReplicationEnabledReadsBackUntilUpdateDisablesIt
{
    private const string Check = "create-table-settings-replication-enabled-reads-back-until-update-disables-it";
    private const string Unset = "<not reported>";
    private const string Uuid = "^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\\z";

    /// <summary>
    /// A table created with settings replication ENABLED reports ENABLED once ACTIVE, still serves
    /// items, and drops the mode after UpdateTable DISABLED; a table created without it reports none.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-settings-replication-enabled-reads-back-until-update-disables-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var budget = Math.Max(20.0, Math.Min(120.0, (ctx.TimeLeftSeconds - 120.0) / 4));

        var plain = FidelityContext.UniqueName("sim2real-ddb-gtsr-plain-");
        await ddb.CreateTableAsync(TableRequest(plain));
        ctx.OnCleanup(DynamoDbItemKeyChecks.DropTableWhenSettled(ddb, plain, budgetSeconds: 150, maxAttempts: 90));

        var synced = FidelityContext.UniqueName("sim2real-ddb-gtsr-on-");
        var request = TableRequest(synced);
        request.GlobalTableSettingsReplicationMode = GlobalTableSettingsReplicationMode.ENABLED;
        var created = await ddb.CreateTableAsync(request);
        ctx.OnCleanup(DynamoDbItemKeyChecks.DropTableWhenSettled(ddb, synced, budgetSeconds: 150, maxAttempts: 90));
        var echoed = Mode(created.TableDescription);
        Ensure(echoed == "ENABLED", $"CreateTable answered settings replication {Py.Repr(echoed)}, expected 'ENABLED'");

        var control = await Settle(ddb, plain, budget);
        var unset = Mode(control);
        Ensure(
            unset == Unset,
            $"a table created without the mode reported settings replication {Py.Repr(unset)}, expected none");

        var table = await ModeBecomes(ddb, synced, "ENABLED", budget);
        Ensure(table.TableName == synced, $"DescribeTable named {Py.Repr(table.TableName)}, not {Py.Repr(synced)}");
        Ensure(table.Replicas is null, $"a single-Region table listed replicas {Py.Repr(table.Replicas?.Select(r => r.RegionName).ToList())}");
        Ensure(
            Regex.IsMatch(table.TableId ?? "", Uuid),
            $"DescribeTable reported a TableId of {(table.TableId ?? "").Length} characters, not a UUID");

        var item = Item(("id", S("row-1")), ("note", S("kept")));
        await ddb.PutItemAsync(synced, item);
        var got = await ddb.ConsistentItem(synced, Item(("id", S("row-1"))));
        Ensure(Py.Equal(got, item), $"GetItem on the settings-replicated table returned {Py.Repr(got)}, expected {Py.Repr(item)}");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = synced, GlobalTableSettingsReplicationMode = GlobalTableSettingsReplicationMode.DISABLED });
        await ModeBecomes(ddb, synced, Unset, budget);

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = synced, GlobalTableSettingsReplicationMode = GlobalTableSettingsReplicationMode.ENABLED });
        var again = await ModeBecomes(ddb, synced, "ENABLED", budget);
        Ensure(again.TableId == table.TableId, "re-enabling settings replication replaced the table");
        var kept = await ddb.ConsistentItem(synced, Item(("id", S("row-1"))));
        Ensure(Py.Equal(kept, item), $"after the mode changes GetItem returned {Py.Repr(kept)}, expected {Py.Repr(item)}");
    }

    private static CreateTableRequest TableRequest(string name) => new()
    {
        TableName = name,
        Tags = [new Tag { Key = "sim2real", Value = Check }],
        AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
        KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
        BillingMode = BillingMode.PAY_PER_REQUEST,
    };

    private static string Mode(TableDescription table) => table.GlobalTableSettingsReplicationMode?.Value ?? Unset;

    /// <summary>DescribeTable until the table is ACTIVE; returns that description.</summary>
    private static Task<TableDescription> Settle(IAmazonDynamoDB ddb, string name, double budgetSeconds) =>
        DynamoDbBoundedWaits.Until(
            async () => (await ddb.DescribeTableAsync(name)).Table,
            table => table.TableStatus?.Value == "ACTIVE",
            budgetSeconds,
            table => $"table stayed {Py.Repr(table.TableStatus)} for {budgetSeconds:0}s, never ACTIVE");

    /// <summary>Poll DescribeTable until the ACTIVE table reports <paramref name="want"/> as its settings mode.</summary>
    private static Task<TableDescription> ModeBecomes(IAmazonDynamoDB ddb, string name, string want, double budgetSeconds) =>
        DynamoDbBoundedWaits.Until(
            () => Settle(ddb, name, budgetSeconds),
            table => Mode(table) == want,
            budgetSeconds,
            table => $"DescribeTable reported settings replication {Py.Repr(Mode(table))}, expected {Py.Repr(want)}");
}
