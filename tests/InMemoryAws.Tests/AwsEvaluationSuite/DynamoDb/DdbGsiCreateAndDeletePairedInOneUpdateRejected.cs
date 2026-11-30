// Translated from behavioral/dynamodb/check_ddb_gsi_create_and_delete_paired_in_one_update_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-create-and-delete-paired-in-one-update-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiCreateAndDeletePairedInOneUpdateRejected
{
    private const string Check = "ddb-gsi-create-and-delete-paired-in-one-update-rejected";

    /// <summary>
    /// Six indexes at CREATE time are legal; pairing a Create with a Delete in ONE UpdateTable is
    /// refused with the same limit a double-Create hits, and neither side of the pair takes effect.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-create-and-delete-paired-in-one-update-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // Positive control: all six indexes ARE accepted in a single CreateTable.
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-onln-", maxAttempts: 60);
        var before = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table
            .GlobalSecondaryIndexes.Select(g => g.IndexName).ToHashSet(StringComparer.Ordinal);
        Ensure(
            before.SetEquals(Indexes.Select(i => i.Name)),
            $"the create produced indexes {Py.Repr(before.Order(StringComparer.Ordinal))}, expected all six -- the control has to " +
            "hold before the rejection means anything");

        // Break exactly one thing: pair one online Create with one online Delete in the same request.
        // The limit is on concurrent online index OPERATIONS, not specifically on two Creates, so a
        // Create+Delete pair must be refused by the same rule a double-Create is.
        var attributeDefs = AttributeDefinitions();
        attributeDefs.Add(new AttributeDefinition("Description", ScalarAttributeType.S));
        var got = await Error(() => ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = name,
            AttributeDefinitions = attributeDefs,
            GlobalSecondaryIndexUpdates =
            [
                new GlobalSecondaryIndexUpdate
                {
                    Create = new CreateGlobalSecondaryIndexAction
                    {
                        IndexName = "DescriptionIndex",
                        KeySchema = [new KeySchemaElement("Description", KeyType.HASH)],
                        Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                    },
                },
                new GlobalSecondaryIndexUpdate { Delete = new DeleteGlobalSecondaryIndexAction { IndexName = "TaskId" } },
            ],
        }));
        var expected = ("LimitExceededException",
            "Subscriber limit exceeded: Only 1 online index can be created or deleted " +
            "simultaneously per table");
        Ensure(
            got == expected,
            $"pairing a Create with a Delete in one UpdateTable raised {ErrorRepr(got)}, expected {ErrorRepr(expected)} " +
            "-- and NOT ValidationException, which is what a request-shape check would give");

        // The effect is absent on BOTH sides of the pair: the delete did not go through either.
        var after = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table
            .GlobalSecondaryIndexes.Select(g => g.IndexName).ToHashSet(StringComparer.Ordinal);
        Ensure(
            after.SetEquals(before),
            $"the index set is {Py.Repr(after.Order(StringComparer.Ordinal))} after the rejected update, expected the untouched " +
            $"{Py.Repr(before.Order(StringComparer.Ordinal))} -- a rejected Create+Delete pair must leave both sides alone");
        Ensure(
            !after.Contains("DescriptionIndex") && after.Contains("TaskId"),
            $"one side of the rejected pair took effect anyway: {Py.Repr(after.Order(StringComparer.Ordinal))}");
    }
}
