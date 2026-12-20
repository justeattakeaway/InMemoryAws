// Translated from behavioral/dynamodb/check_legacy_attribute_updates_add_scalar_or_set_onto_stored_list_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.legacy-attribute-updates-add-scalar-or-set-onto-stored-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LegacyAttributeUpdatesAddScalarOrSetOntoStoredListRejected
{
    private const string Check = "legacy-attribute-updates-add-scalar-or-set-onto-stored-list-rejected";
    private static readonly (string?, string?) Mismatch = ("ValidationException", "Type mismatch for attribute to update");

    /// <summary>
    /// Legacy AttributeUpdates ADD of a number or a string set onto a stored list is refused as a
    /// type mismatch and leaves the item as it was, while ADD of a list onto it appends.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.legacy-attribute-updates-add-scalar-or-set-onto-stored-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-lgadd-");
        await ddb.CreateKeyedTable(table, "route_id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("route_id", S("r-north-7")));
        var stored = Item(("route_id", S("r-north-7")), ("stops", L(S("depot"), N("14"))), ("legs", N("2")));
        await ddb.PutItemAsync(table, stored);

        Task<Dictionary<string, AttributeValue>?> Read() => ddb.ConsistentItem(table, key);

        UpdateItemRequest Adds(params (string Name, AttributeValue Value)[] adds)
        {
            var updates = new Dictionary<string, AttributeValueUpdate>(StringComparer.Ordinal);
            foreach (var (name, value) in adds)
            {
                updates[name] = new AttributeValueUpdate { Action = AttributeAction.ADD, Value = value };
            }

            return new UpdateItemRequest { TableName = table, Key = key, AttributeUpdates = updates };
        }

        static Func<string, string> Applied() => answer => $"the update was expected to be refused but it applied: {answer}";

        var numberOntoList = (await Refusal(() => ddb.UpdateItemAsync(Adds(("stops", N("1")))), Applied())).CodeAndMessage();
        Ensure(numberOntoList == Mismatch, $"ADD of a number onto a stored list answered {Py.Repr(numberOntoList)}, expected {Py.Repr(Mismatch)}");

        var setOntoList = (await Refusal(() => ddb.UpdateItemAsync(Adds(("legs", N("1")), ("stops", SS("harbour")))), Applied())).CodeAndMessage();
        Ensure(setOntoList == Mismatch, $"ADD of a string set onto a stored list answered {Py.Repr(setOntoList)}, expected {Py.Repr(Mismatch)}");

        var afterRefusals = await Read();
        Ensure(
            Py.Equal(afterRefusals, stored),
            $"after both refused updates the item is {Py.Repr(afterRefusals)}, expected it unchanged: {Py.Repr(stored)}");

        var request = Adds(("legs", N("1")), ("stops", L(S("harbour"))));
        request.ReturnValues = ReturnValue.ALL_NEW;
        var appended = (await ddb.UpdateItemAsync(request)).Attributes;
        var expected = Item(("route_id", S("r-north-7")), ("stops", L(S("depot"), N("14"), S("harbour"))), ("legs", N("3")));
        Ensure(Py.Equal(appended, expected), $"ADD of a list onto the stored list returned {Py.Repr(appended)}, expected {Py.Repr(expected)}");
        var final = await Read();
        Ensure(Py.Equal(final, expected), $"read-back after the list ADD is {Py.Repr(final)}, expected {Py.Repr(expected)}");
    }
}
