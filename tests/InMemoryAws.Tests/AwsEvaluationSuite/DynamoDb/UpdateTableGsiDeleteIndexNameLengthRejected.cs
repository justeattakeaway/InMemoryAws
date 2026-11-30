// Translated from behavioral/dynamodb/check_update_table_gsi_delete_index_name_length_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-gsi-delete-index-name-length-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableGsiDeleteIndexNameLengthRejected
{
    private const string Check = "update-table-gsi-delete-index-name-length-rejected";
    private const string IndexName = "byr"; // exactly the 3-character minimum, so the accepted delete sits on the boundary

    /// <summary>The table once it and every index on it are ACTIVE.</summary>
    private static async Task<TableDescription> Settled(IAmazonDynamoDB ddb, string name, double budgetSeconds = 270.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            var statuses = (table.GlobalSecondaryIndexes ?? []).Select(g => g.IndexStatus?.Value).ToList();
            if (table.TableStatus?.Value == "ACTIVE" && statuses.All(s => s == "ACTIVE"))
            {
                return table;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table {Py.Repr(table.TableStatus)} with indexes {Py.Repr(statuses)} did not settle");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }
    }

    /// <summary>
    /// A GSI Delete naming an index of 2 or of 256 characters is refused with ValidationException
    /// and the index survives; deleting the real 3-character index is accepted and removes it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-gsi-delete-index-name-length-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var raw = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-behav-gsidel-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = [new("sku", KeyType.HASH)],
            AttributeDefinitions = [new("sku", ScalarAttributeType.S), new("region", ScalarAttributeType.S)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = IndexName,
                    KeySchema = [new("region", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name, waitMaxAttempts: 60));
        await Settled(ddb, name);

        foreach (var (bad, bound) in new[] { ("by", "greater than or equal to 3"), (new string('r', 256), "less than or equal to 255") })
        {
            var got = await DynamoDbTableChecks.RefusalOf(
                () => raw.UpdateTableAsync(new UpdateTableRequest
                {
                    TableName = name,
                    GlobalSecondaryIndexUpdates = [new GlobalSecondaryIndexUpdate { Delete = new DeleteGlobalSecondaryIndexAction { IndexName = bad } }],
                }),
                answer => $"the request was accepted instead of refused: {answer}");
            (string?, string?) want = (
                "ValidationException",
                $"1 validation error detected: Value '{bad}' at "
                + "'globalSecondaryIndexUpdates.1.member.delete.indexName' failed to satisfy "
                + $"constraint: Member must have length {bound}");
            Ensure(got == want, $"Delete of a {bad.Length}-char index name answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        }

        var kept = (await ddb.DescribeTableAsync(name)).Table;
        var names = (kept.GlobalSecondaryIndexes ?? []).Select(g => g.IndexName).ToList();
        Ensure(names.SequenceEqual([IndexName]) && kept.TableStatus?.Value == "ACTIVE",
            $"after the refused deletes the table is {Py.Repr(kept.TableStatus)} with indexes {Py.Repr(names)}");

        await ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = name,
            GlobalSecondaryIndexUpdates = [new GlobalSecondaryIndexUpdate { Delete = new DeleteGlobalSecondaryIndexAction { IndexName = IndexName } }],
        });
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(270);
        while (true)
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            var left = (table.GlobalSecondaryIndexes ?? []).Select(g => g.IndexName).ToList();
            if (left.Count == 0 && table.TableStatus?.Value == "ACTIVE")
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"index delete did not complete: table {Py.Repr(table.TableStatus)}, {Py.Repr(left)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        var gone = await DynamoDbTableChecks.RefusalOf(
            () => ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = IndexName,
                KeyConditionExpression = "#r = :r",
                ExpressionAttributeNames = Names(("#r", "region")),
                ExpressionAttributeValues = Item((":r", S("west"))),
            }),
            answer => $"the request was accepted instead of refused: {answer}");
        Ensure(gone == ("ValidationException", $"The table does not have the specified index: {IndexName}"),
            $"querying the deleted index answered {Py.Repr(gone)}");
    }
}
