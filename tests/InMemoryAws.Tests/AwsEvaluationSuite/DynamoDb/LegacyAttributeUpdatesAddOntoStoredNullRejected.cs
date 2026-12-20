// Translated from behavioral/dynamodb/check_legacy_attribute_updates_add_onto_stored_null_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.legacy-attribute-updates-add-onto-stored-null-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LegacyAttributeUpdatesAddOntoStoredNullRejected
{
    private const string Check = "legacy-attribute-updates-add-onto-stored-null-rejected";
    private const string LegacyAddOnNull = "Type mismatch for attribute to update";

    /// <summary>
    /// A legacy AttributeUpdates ADD onto an attribute stored as NULL is refused, for a Number and a
    /// Number Set value alike, and changes nothing; after a PUT stores a Number there the ADD applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.legacy-attribute-updates-add-onto-stored-null-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-legaddnull-");
        await ddb.CreateKeyedTable(table, "slot", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        var left = ctx.TimeLeftSeconds;
        await ddb.UntilActive(table, Math.Max(30.0, left - 60.0), status => $"table {Py.Repr(table)} stayed {Py.Repr(status)} past the wait");

        var key = Item(("slot", S("meter-a")));
        var written = Item(("slot", S("meter-a")), ("reading", Null()), ("count", N("2")));
        await ddb.PutItemAsync(table, written);

        Task<Dictionary<string, AttributeValue>?> Read() => ddb.ConsistentItem(table, key);

        Task<UpdateItemResponse> Update(params (string Name, AttributeAction Action, AttributeValue Value)[] updates)
        {
            var attributeUpdates = new Dictionary<string, AttributeValueUpdate>(StringComparer.Ordinal);
            foreach (var (name, action, value) in updates)
            {
                attributeUpdates[name] = new AttributeValueUpdate { Action = action, Value = value };
            }

            return ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, AttributeUpdates = attributeUpdates });
        }

        static Func<string, string> Accepted() => reply => $"the legacy ADD onto a NULL attribute was accepted: {reply}";

        foreach (var value in new[] { N("4"), NS("4") })
        {
            var got = (await Refusal(() => Update(("reading", AttributeAction.ADD, value)), Accepted())).CodeAndMessage();
            Ensure(
                got == ("ValidationException", LegacyAddOnNull),
                $"legacy ADD of {Py.Repr(value)} onto a NULL attribute answered {Py.Repr(got)}, " +
                $"expected {Py.Repr(("ValidationException", LegacyAddOnNull))}");
        }

        // The refused ADD shares its request with a legal one: neither may land.
        var paired = (await Refusal(
            () => Update(("count", AttributeAction.ADD, N("1")), ("reading", AttributeAction.ADD, N("4"))),
            Accepted())).CodeAndMessage();
        Ensure(
            paired == ("ValidationException", LegacyAddOnNull),
            $"a request pairing a legal ADD with an ADD onto NULL answered {Py.Repr(paired)}");
        var after = await Read();
        Ensure(Py.Equal(after, written), $"refused legacy ADDs changed the item to {Py.Repr(after)}");

        // Legal neighbour: the same ADD onto the stored Number applies.
        var reply = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            AttributeUpdates = new() { ["count"] = new AttributeValueUpdate { Action = AttributeAction.ADD, Value = N("1") } },
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(reply.Attributes, Item(("count", N("3")))),
            $"legacy ADD onto a Number returned {Py.Repr(reply.Attributes)}, expected count 3");

        // Restore: PUT a Number over the NULL, then the identical refused ADD applies.
        await Update(("reading", AttributeAction.PUT, N("10")));
        await Update(("reading", AttributeAction.ADD, N("4")));
        var final = await Read();
        var want = Item(("slot", S("meter-a")), ("reading", N("14")), ("count", N("3")));
        Ensure(Py.Equal(final, want), $"after the accepted updates the item reads {Py.Repr(final)}, expected {Py.Repr(want)}");
    }
}
