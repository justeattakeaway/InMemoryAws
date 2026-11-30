// Translated from behavioral/dynamodb/check_legacy_attribute_updates_expected_mismatch_returns_stored_item_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.legacy-attribute-updates-expected-mismatch-returns-stored-item-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LegacyAttributeUpdatesExpectedMismatchReturnsStoredItemRejected
{
    private const string Check = "legacy-attribute-updates-expected-mismatch-returns-stored-item-rejected";

    /// <summary>
    /// A legacy AttributeUpdates write whose Expected value differs from the stored one is refused,
    /// hands back the stored item only when ALL_OLD is asked for, and leaves the item unchanged.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.legacy-attribute-updates-expected-mismatch-returns-stored-item-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddbau-");
        await ddb.CreateKeyedTable(table, "ticket", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("ticket", S("T-1042")));
        var stored = Item(("ticket", S("T-1042")), ("state", S("open")), ("owner", S("Jane Doe")), ("hits", N("3")));
        await ddb.PutItemAsync(table, stored);

        Dictionary<string, AttributeValueUpdate> Move() => new(StringComparer.Ordinal)
        {
            ["state"] = new AttributeValueUpdate { Value = S("closed"), Action = AttributeAction.PUT },
        };
        Dictionary<string, ExpectedAttributeValue> Expected(string state) => new(StringComparer.Ordinal)
        {
            ["state"] = new ExpectedAttributeValue { Value = S(state) },
        };

        var exc = await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                AttributeUpdates = Move(),
                Expected = Expected("triaged"),
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            }),
            output => $"the call was expected to be refused but returned {output}");
        var got = exc.CodeAndMessage();
        Ensure(got == ConditionFailed, $"mismatched Expected gave {Py.Repr(got)}");
        Ensure(
            Py.Equal(exc.OldItem(), stored),
            $"ALL_OLD on the refusal returned {Py.Repr(exc.OldItem())}, expected the stored {Py.Repr(stored)}");

        exc = await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, AttributeUpdates = Move(), Expected = Expected("triaged") }),
            output => $"the call was expected to be refused but returned {output}");
        got = exc.CodeAndMessage();
        Ensure(got == ConditionFailed, $"refusal without ALL_OLD gave {Py.Repr(got)}");
        Ensure(
            exc.OldItem() is null,
            $"a refusal that did not ask for ALL_OLD still carried Item {Py.Repr(exc.OldItem())}");

        var after = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(after, stored), $"the refused updates changed the item to {Py.Repr(after)}; expected {Py.Repr(stored)}");

        var done = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            AttributeUpdates = Move(),
            Expected = Expected("open"),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            ReturnValues = ReturnValue.UPDATED_OLD,
        });
        Ensure(
            Py.Equal(done.Attributes, Item(("state", S("open")))),
            $"the matching update reported UPDATED_OLD {Py.Repr(done.Attributes)}, expected state=open");
        var final = await ddb.ConsistentItem(table, key);
        var want = new Dictionary<string, AttributeValue>(stored, StringComparer.Ordinal) { ["state"] = S("closed") };
        Ensure(Py.Equal(final, want), $"after the matching update the item is {Py.Repr(final)}");
    }
}
