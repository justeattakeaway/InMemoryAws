// Translated from behavioral/dynamodb/check_update_table_gsi_update_index_name_off_pattern_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-gsi-update-index-name-off-pattern-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableGsiUpdateIndexNameOffPatternRejected
{
    private const string Check = "update-table-gsi-update-index-name-off-pattern-rejected";

    private static ProvisionedThroughput One() => new() { ReadCapacityUnits = 1, WriteCapacityUnits = 1 };

    private static async Task<string> GsiState(IAmazonDynamoDB ddb, string table)
    {
        var t = (await ddb.DescribeTableAsync(table)).Table;
        return Py.Repr((t.TableStatus?.Value, (t.GlobalSecondaryIndexes ?? [])
            .Select(g => (g.IndexName, g.IndexStatus?.Value, g.ProvisionedThroughput.ReadCapacityUnits, g.ProvisionedThroughput.WriteCapacityUnits))
            .ToList()));
    }

    private static Task<UpdateTableResponse> UpdateIndex(IAmazonDynamoDB ddb, string table, string index) =>
        ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = table,
            GlobalSecondaryIndexUpdates =
            [
                new GlobalSecondaryIndexUpdate
                {
                    Update = new UpdateGlobalSecondaryIndexAction
                    {
                        IndexName = index,
                        ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 2, WriteCapacityUnits = 2 },
                    },
                },
            ],
        });

    /// <summary>
    /// A GSI Update whose IndexName holds a character outside [a-zA-Z0-9_.-] is refused on the
    /// pattern and leaves the index as it was; a well-formed name gets past that check to the lookup.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-gsi-update-index-name-off-pattern-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-gsiname-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("id", ScalarAttributeType.S), new("shelf", ScalarAttributeType.S)],
            KeySchema = [new("id", KeyType.HASH)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = One(),
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = "by_shelf",
                    KeySchema = [new("shelf", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                    ProvisionedThroughput = One(),
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var before = await GsiState(ddb, table);
        Ensure(before == Py.Repr(("ACTIVE", new List<(string, string, long, long)> { ("by_shelf", "ACTIVE", 1, 1) })),
            $"table and index were expected ACTIVE at 1/1 before the update: {before}");

        const string bad = "by shelf";
        var got = await DynamoDbTableChecks.RefusalOf(() => UpdateIndex(ddb, table, bad),
            answer => $"the call was expected to be refused but succeeded: {answer}");
        (string?, string?) want = (
            "ValidationException",
            $"1 validation error detected: Value '{bad}' at "
            + "'globalSecondaryIndexUpdates.1.member.update.indexName' failed to satisfy constraint: "
            + "Member must satisfy regular expression pattern: [a-zA-Z0-9_.-]+");
        Ensure(got == want, $"IndexName {Py.Repr(bad)}: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        var after = await GsiState(ddb, table);
        Ensure(after == before, $"the refused update changed the table or index: {after}");

        const string absent = "by.shelf-2";
        got = await DynamoDbTableChecks.RefusalOf(() => UpdateIndex(ddb, table, absent),
            answer => $"the call was expected to be refused but succeeded: {answer}");
        want = ("ResourceNotFoundException", $"Requested resource not found: Index {absent} for table {table}");
        Ensure(got == want, $"well-formed absent IndexName {Py.Repr(absent)}: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        var final = await GsiState(ddb, table);
        Ensure(final == before, $"the update of an absent index changed the table: {final}");
    }
}
