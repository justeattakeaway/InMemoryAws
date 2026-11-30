// Translated from behavioral/dynamodb/check_update_item_attribute_type_list_on_a_map_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-list-on-a-map-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeListOnAMapRejected
{
    private const string Check = "update-item-attribute-type-list-on-a-map-rejected";

    /// <summary>
    /// attribute_type with type L on a map attribute, even an empty one, refuses the update and
    /// leaves the item as it was; type M on the same map, and on a nested map path, applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-list-on-a-map-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-maptype-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("profile-7")));
        await ddb.PutItemAsync(table, Item(
            ("id", S("profile-7")),
            ("empty", M()),
            ("settings", M(("ui", M(("theme", S("dark"))))))));

        Task<UpdateItemResponse> GuardedTag(string path, Dictionary<string, string> names, string typeName, string label)
        {
            var allNames = new Dictionary<string, string>(names, StringComparer.Ordinal) { ["#label"] = "label" };
            return ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #label = :label",
                ConditionExpression = $"attribute_type({path}, :t)",
                ExpressionAttributeNames = allNames,
                ExpressionAttributeValues = Item((":t", S(typeName)), (":label", S(label))),
            });
        }

        var top = Names(("#m", "empty"));
        await GuardedTag("#m", top, "M", "first");
        var afterControl = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(afterControl.GetValueOrDefault("label"), S("first")),
            $"attribute_type M on an empty map left label at {Py.Repr(afterControl.GetValueOrDefault("label"))}, " +
            "expected 'first'");

        var got = (await Refusal(
            () => GuardedTag("#m", top, "L", "second"),
            answer => $"attribute_type L on a map attribute was applied: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"attribute_type L on a map attribute gave {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
        var afterRefusal = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(afterRefusal, afterControl),
            $"the refused update changed the item to {Py.Repr(afterRefusal)}, expected {Py.Repr(afterControl)}");

        await GuardedTag("#s.#ui", Names(("#s", "settings"), ("#ui", "ui")), "M", "third");
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final.GetValueOrDefault("label"), S("third")),
            "attribute_type M on the nested map path settings.ui left label at " +
            $"{Py.Repr(final.GetValueOrDefault("label"))}, expected 'third'");
        Ensure(
            Py.Equal(final.GetValueOrDefault("empty"), M()),
            $"the empty map attribute reads {Py.Repr(final.GetValueOrDefault("empty"))} after the updates, expected {{}}");
    }
}
