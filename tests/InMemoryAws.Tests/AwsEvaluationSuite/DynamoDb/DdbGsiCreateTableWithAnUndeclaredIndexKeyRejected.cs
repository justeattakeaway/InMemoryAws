// Translated from behavioral/dynamodb/check_ddb_gsi_create_table_with_an_undeclared_index_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-create-table-with-an-undeclared-index-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiCreateTableWithAnUndeclaredIndexKeyRejected
{
    private const string Check = "ddb-gsi-create-table-with-an-undeclared-index-key-rejected";

    /// <summary>
    /// A CreateTable whose index names an attribute missing from AttributeDefinitions is refused
    /// with the exact message naming the first invalid index's whole key schema, and leaves no table
    /// behind -- even when the missing attribute backs a second index in a different key role.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-create-table-with-an-undeclared-index-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var doomed = FidelityContext.UniqueName("sim2real-ddbgsi-bad-");

        // Break exactly one thing: drop TaskStatus from AttributeDefinitions while it still backs the
        // HASH key of one index and the RANGE key of another. Cleanup is registered BEFORE the create,
        // because a target that wrongly ACCEPTS it leaves a real table behind and the assertion below
        // would abort before any cleanup could be registered.
        ctx.OnCleanup(() => DropIfPresent(ddb, doomed));
        var (code, message) = await Error(() => ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = doomed,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
            KeySchema = [new KeySchemaElement("ContentId", KeyType.HASH), new KeySchemaElement("TaskId", KeyType.RANGE)],
            AttributeDefinitions = AttributeDefinitions("TaskStatus"),
            BillingMode = BillingMode.PAY_PER_REQUEST,
            GlobalSecondaryIndexes = IndexDefs(),
        }));
        Ensure(
            code == "ValidationException",
            $"a create whose index keys on an undeclared attribute raised {Py.Repr(code)}, expected " +
            "'ValidationException'");
        const string expectedMsg =
            "One or more parameter values were invalid: Some index key attributes are not defined " +
            "in AttributeDefinitions. Keys: [TaskStatus, CreationTime], AttributeDefinitions: " +
            "[CreationTime, AssignedTo, ContentId, TaskId, Priority]";
        Ensure(
            message == expectedMsg,
            $"got message {Py.Repr(message)}, expected {Py.Repr(expectedMsg)} -- on the FIRST invalid index " +
            "(TaskStatus_CreationTime, HASH=TaskStatus RANGE=CreationTime) real AWS reports that " +
            "index's whole key schema, not just the one missing attribute");

        // The effect is absent: no table of that name exists.
        var (absent, absentMsg) = await Error(() => ddb.DescribeTableAsync(new DescribeTableRequest { TableName = doomed }));
        Ensure(
            absent == "ResourceNotFoundException",
            $"DescribeTable on the rejected name answered {Py.Repr(absent)}, expected " +
            "'ResourceNotFoundException' -- a rejected create must leave nothing behind");
        var expectedAbsentMsg = $"Requested resource not found: Table: {doomed} not found";
        Ensure(absentMsg == expectedAbsentMsg, $"got message {Py.Repr(absentMsg)}, expected {Py.Repr(expectedAbsentMsg)}");

        // The positive control: the SAME index definitions with the complete declarations succeed, and
        // TaskStatus resolves correctly in both of its roles.
        var good = await CreateTable(ctx, Check, "sim2real-ddbgsi-good-");
        var gsis = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = good })).Table.GlobalSecondaryIndexes;
        var names = gsis.Select(g => g.IndexName).ToHashSet(StringComparer.Ordinal);
        Ensure(
            names.SetEquals(Indexes.Select(i => i.Name)),
            $"the control create produced indexes {Py.Repr(names.Order(StringComparer.Ordinal))}, expected all six -- the index " +
            "definitions are right, only the declaration list was incomplete");
        var byName = gsis.ToDictionary(g => g.IndexName, g => g.KeySchema, StringComparer.Ordinal);
        var hashRole = byName["TaskStatus_CreationTime"].Where(k => k.KeyType == KeyType.HASH).Select(k => k.AttributeName).ToHashSet();
        var rangeRole = byName["AssignedTo_TaskStatus"].Where(k => k.KeyType == KeyType.RANGE).Select(k => k.AttributeName).ToHashSet();
        Ensure(
            hashRole.SetEquals(["TaskStatus"]) && rangeRole.SetEquals(["TaskStatus"]),
            "expected TaskStatus as HASH on TaskStatus_CreationTime and RANGE on " +
            $"AssignedTo_TaskStatus, got hash={Py.Repr(hashRole)} range={Py.Repr(rangeRole)} -- when fully " +
            "declared, the same attribute serves both roles");
    }

    /// <summary>Delete <paramref name="table"/> if a wrongly-accepted create left one behind; raises on any other failure.</summary>
    private static async Task DropIfPresent(IAmazonDynamoDB ddb, string table)
    {
        var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(table));
        if (error is not null && error.Code != "ResourceNotFoundException")
        {
            throw error.Exception;
        }
    }
}
