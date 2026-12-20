// Translated from behavioral/dynamodb/check_legacy_attribute_updates_dotted_name_writes_top_level_attribute_beside_boolean.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.legacy-attribute-updates-dotted-name-writes-top-level-attribute-beside-boolean</summary>
[Category("AwsEvaluationSuite")]
public sealed class LegacyAttributeUpdatesDottedNameWritesTopLevelAttributeBesideBoolean
{
    private const string Check = "legacy-attribute-updates-dotted-name-writes-top-level-attribute-beside-boolean";

    /// <summary>
    /// A legacy AttributeUpdates key containing a dot names one top-level attribute, so PUT on
    /// "armed.since" succeeds beside a stored Boolean "armed", which a dotted projection path misses.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.legacy-attribute-updates-dotted-name-writes-top-level-attribute-beside-boolean")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-audot-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        var attempts = Math.Max(15, (int)((ctx.TimeLeftSeconds - 40.0) / 2));
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: attempts));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: attempts);

        var key = Item(("pk", S("alarm-3")));
        await ddb.PutItemAsync(table, Item(("pk", S("alarm-3")), ("armed", Bool(true))));

        var written = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            AttributeUpdates = new() { ["armed.since"] = new AttributeValueUpdate { Action = AttributeAction.PUT, Value = N("1700") } },
            ReturnValues = ReturnValue.ALL_NEW,
        });
        var expected = Item(("pk", S("alarm-3")), ("armed", Bool(true)), ("armed.since", N("1700")));
        Ensure(
            Py.Equal(written.Attributes, expected),
            $"PUT on the dotted name returned {Py.Repr(written.Attributes)}, expected {Py.Repr(expected)}");

        var stored = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(stored, expected), $"a consistent read returned {Py.Repr(stored)}, expected {Py.Repr(expected)}");

        var byName = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = key,
            ConsistentRead = true,
            ProjectionExpression = "#d",
            ExpressionAttributeNames = Names(("#d", "armed.since")),
        });
        Ensure(
            Py.Equal(byName.Item, Item(("armed.since", N("1700")))),
            $"projecting the dotted name through a placeholder returned {Py.Repr(byName.Item)}, " +
            "expected only armed.since = 1700");

        var byPath = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = key,
            ConsistentRead = true,
            ProjectionExpression = "armed.since",
        });
        Ensure(
            (byPath.Item?.Count ?? 0) == 0,
            $"the unescaped projection armed.since, a path under the Boolean, returned " +
            $"{Py.Repr(byPath.Item)}, expected no attributes");
    }
}
