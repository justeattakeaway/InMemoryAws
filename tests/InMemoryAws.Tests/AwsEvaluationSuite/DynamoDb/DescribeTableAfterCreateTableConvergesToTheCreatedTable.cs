// Translated from behavioral/dynamodb/check_describe_table_after_create_table_converges_to_the_created_table.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTableChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.describe-table-after-create-table-converges-to-the-created-table</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeTableAfterCreateTableConvergesToTheCreatedTable
{
    private const string Check = "describe-table-after-create-table-converges-to-the-created-table";

    /// <summary>
    /// Right after CreateTable, DescribeTable may answer only the exact table-not-found refusal until it
    /// shows the table CreateTable described (same TableId, TableArn and keys), which reaches ACTIVE.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_DescribeTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.describe-table-after-create-table-converges-to-the-created-table")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-desc-");
        var never = FidelityContext.UniqueName("sim2real-never-");

        var (found, absent) = await FidelityContext.Capture(() => ddb.DescribeTableAsync(never));
        Ensure(
            absent?.CodeAndMessage() == TableNotFound(never),
            $"DescribeTable of a never-created table answered {(absent is null ? Py.Repr(found!.Table.TableName) : Py.Repr(absent.CodeAndMessage()))}");

        List<KeySchemaElement> keys = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)];
        var created = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = keys,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("sk", ScalarAttributeType.N)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).TableDescription;
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 150));

        // CreateTable starts the transition, so its own status may be either value of the model enum.
        Ensure(created.TableStatus?.Value is "CREATING" or "ACTIVE", $"CreateTable status {Py.Repr(created.TableStatus)}");
        Ensure(created.TableName == name, $"CreateTable described {Py.Repr(created.TableName)}");
        Ensure(
            Regex.IsMatch(created.TableArn, $"^arn:[^:]+:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(name)}\\z"),
            $"CreateTable TableArn {Py.Repr(created.TableArn)}");
        Ensure(
            Regex.IsMatch(created.TableId, "^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\\z"),
            $"CreateTable TableId {Py.Repr(created.TableId)}");

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Cap(ctx, 240.0, 90.0, 5.0));
        TableDescription seen;
        while (true)
        {
            var (described, refused) = await FidelityContext.Capture(() => ddb.DescribeTableAsync(name));
            if (described?.Table is { TableStatus.Value: "ACTIVE" } active)
            {
                seen = active;
                break;
            }

            if (refused is not null)
            {
                // Metadata of a new table is read eventually consistently; only not-found may show.
                Ensure(refused.CodeAndMessage() == TableNotFound(name), $"DescribeTable of the new table answered {Py.Repr(refused.CodeAndMessage())}");
            }
            else
            {
                Ensure(described!.Table.TableStatus?.Value == "CREATING", $"new table read as {Py.Repr(described.Table.TableStatus)}");
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail(
                    $"table {name} did not reach ACTIVE; last read " +
                    (refused is null ? Py.Repr(described!.Table.TableStatus) : Py.Repr(refused.CodeAndMessage())));
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Ensure(
            seen.TableId == created.TableId,
            $"DescribeTable shows TableId {Py.Repr(seen.TableId)}, CreateTable returned {Py.Repr(created.TableId)}");
        Ensure(seen.TableArn == created.TableArn, $"DescribeTable TableArn {Py.Repr(seen.TableArn)}");
        Ensure(
            Py.Equal(KeySchemaDicts(seen.KeySchema), KeySchemaDicts(keys)),
            $"DescribeTable KeySchema {Py.Repr(KeySchemaDicts(seen.KeySchema))}, expected {Py.Repr(KeySchemaDicts(keys))}");
        Ensure(
            seen.CreationDateTime is not null && seen.CreationDateTime == created.CreationDateTime,
            $"CreationDateTime moved from {created.CreationDateTime:O} to {seen.CreationDateTime:O}");
        Ensure(seen.BillingModeSummary?.BillingMode?.Value == "PAY_PER_REQUEST", Py.Repr(seen.BillingModeSummary?.BillingMode));

        // The listing is read eventually too: poll until the new table is named.
        while (true)
        {
            var listed = new List<string>();
            var start = name[..^1];
            while (!string.IsNullOrEmpty(start))
            {
                var page = await ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = start });
                listed.AddRange(page.TableNames ?? []);
                if ((page.TableNames ?? []).Exists(t => string.CompareOrdinal(t, name) > 0))
                {
                    break;
                }

                start = page.LastEvaluatedTableName;
            }

            if (listed.Contains(name))
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"ListTables after ACTIVE never held {Py.Repr(name)}; it read {Py.Repr(listed.Take(5).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
