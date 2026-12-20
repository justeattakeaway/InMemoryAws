// Translated from behavioral/dynamodb/check_update_item_list_append_on_absent_nested_map_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-on-absent-nested-map-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendOnAbsentNestedMapKeyRejected
{
    private const string Check = "update-item-list-append-on-absent-nested-map-key-rejected";

    /// <summary>
    /// list_append naming a key a stored Map lacks is refused as a missing attribute, while the
    /// present key appends and an if_not_exists fallback on the absent key seeds it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-on-absent-nested-map-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-ddb-mapkey-");
        await ddb.CreateKeyedTable(name, "pk", Check);
        double SecondsForWait() => Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 45.0));
        ctx.OnCleanup(() => DropTableWithin(ddb, name, SecondsForWait())());
        await ddb.UntilActive(name, SecondsForWait(), _ => $"table {Py.Repr(name)} never reached ACTIVE", intervalSeconds: 1.0);

        const string missing = "The provided expression refers to an attribute that does not exist in the item";
        var key = Item(("pk", S("order-41")));
        await ddb.PutItemAsync(name, Item(("pk", S("order-41")), ("meta", M(("steps", L(S("packed")))))));
        var step = Item((":step", L(S("shipped"))));

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET meta.steps = list_append(meta.steps, :step)",
            ExpressionAttributeValues = step,
        });
        var twoSteps = L(S("packed"), S("shipped"));
        var first = (await ddb.ConsistentItem(name, key))!;
        Ensure(Py.Equal(first["meta"], M(("steps", twoSteps))), $"appending to the present key meta.steps left meta as {Py.Repr(first["meta"])}");

        var (code, message) = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = name,
                Key = key,
                UpdateExpression = "SET meta.notes = list_append(meta.notes, :step)",
                ExpressionAttributeValues = step,
            }),
            result => $"expected a refusal, the update returned {result}");
        Ensure(
            Py.Equal((code, message), ("ValidationException", missing)),
            $"list_append on the absent key meta.notes answered {Py.Repr(code)}: {Py.Repr(message)}");
        var untouched = await ddb.ConsistentItem(name, key);
        Ensure(
            Py.Equal(untouched, Item(("pk", S("order-41")), ("meta", M(("steps", twoSteps))))),
            $"the refused append changed the item to {Py.Repr(untouched)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET meta.notes = list_append(if_not_exists(meta.notes, :none), :step)",
            ExpressionAttributeValues = Item((":step", L(S("shipped"))), (":none", L())),
        });
        var final = (await ddb.ConsistentItem(name, key))!;
        var want = M(("steps", twoSteps), ("notes", L(S("shipped"))));
        Ensure(Py.Equal(final["meta"], want), $"seeding the absent key through if_not_exists left meta as {Py.Repr(final["meta"])}");
    }
}
