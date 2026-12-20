// Translated from behavioral/dynamodb/check_legacy_attribute_updates_add_list_onto_stored_boolean_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.legacy-attribute-updates-add-list-onto-stored-boolean-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LegacyAttributeUpdatesAddListOntoStoredBooleanRejected
{
    private const string Check = "legacy-attribute-updates-add-list-onto-stored-boolean-rejected";
    private const string TypeMismatch = "Type mismatch for attribute to update";

    /// <summary>
    /// A legacy AttributeUpdates ADD of a List value onto a stored Boolean is refused and the
    /// item keeps every value, while the same ADD onto a stored List appends the element.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.legacy-attribute-updates-add-list-onto-stored-boolean-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-auaddl-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: PollAttempts(ctx)));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: PollAttempts(ctx));

        var key = Item(("pk", S("switchboard")));
        var stored = Item(("pk", S("switchboard")), ("armed", Bool(false)), ("events", L(S("boot"))));
        await ddb.PutItemAsync(table, stored);
        var tail = L(S("toggle"));

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                AttributeUpdates = new() { ["armed"] = new AttributeValueUpdate { Action = AttributeAction.ADD, Value = tail } },
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            (code, message) == ("ValidationException", TypeMismatch),
            $"legacy ADD of a List onto the stored Boolean answered {Py.Repr(code)} {Py.Repr(message)}, " +
            $"expected ValidationException {Py.Repr(TypeMismatch)}");

        var afterRefusal = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(afterRefusal, stored), $"the refused ADD changed the item to {Py.Repr(afterRefusal)}, expected {Py.Repr(stored)}");

        var applied = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            AttributeUpdates = new() { ["events"] = new AttributeValueUpdate { Action = AttributeAction.ADD, Value = tail } },
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        var grown = L(S("boot"), S("toggle"));
        Ensure(
            Py.Equal(applied.Attributes, Item(("events", grown))),
            $"legacy ADD of a List onto the stored List returned {Py.Repr(applied.Attributes)}, " +
            $"expected {{'events': {Py.Repr(grown)}}}");

        var final = await ddb.ConsistentItem(table, key);
        var expected = Item(("pk", S("switchboard")), ("armed", Bool(false)), ("events", grown));
        Ensure(Py.Equal(final, expected), $"a consistent read returned {Py.Repr(final)}, expected {Py.Repr(expected)}");
    }

    /// <summary>Waiter attempts at 2 s each that fit the check's remaining time, at least 15.</summary>
    private static int PollAttempts(FidelityContext ctx) => Math.Max(15, (int)((ctx.TimeLeftSeconds - 40.0) / 2));
}
