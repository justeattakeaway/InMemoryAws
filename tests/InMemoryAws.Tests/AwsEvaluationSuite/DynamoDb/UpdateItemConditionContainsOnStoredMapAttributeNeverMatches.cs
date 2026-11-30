// Translated from behavioral/dynamodb/check_update_item_condition_contains_on_stored_map_attribute_never_matches.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-on-stored-map-attribute-never-matches</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsOnStoredMapAttributeNeverMatches
{
    private const string Check = "update-item-condition-contains-on-stored-map-attribute-never-matches";

    /// <summary>
    /// contains(path, :v) is false, not an error, when path holds a Map: a key, a value or the
    /// whole map never match, NOT contains(...) holds, and a List or nested String still matches.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-on-stored-map-attribute-never-matches")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-mapcontains-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("doc")));
        var settings = M(("theme", S("dark")));
        await ddb.PutItemAsync(
            table,
            Item(("id", S("doc")), ("settings", settings), ("labels", L(S("theme"))), ("mark", S("start"))));

        Task<UpdateItemResponse> Guarded(string condition, AttributeValue value, string label) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET mark = :label",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":v", value), (":label", S(label))),
        });

        async Task<string> Mark() => (await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = key, ConsistentRead = true })).Item["mark"].S;

        await Guarded("contains(labels, :v)", S("theme"), "list-holds");
        var listed = await Mark();
        Ensure(listed == "list-holds", $"contains on a List holding 'theme' did not apply; mark is {Py.Repr(listed)}");

        foreach (var value in new[] { S("theme"), S("dark"), settings })
        {
            var got = (await Refusal(
                () => Guarded("contains(settings, :v)", value, "map-matched"),
                answer => $"the conditional update was expected to fail but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(got, ConditionFailed),
                $"contains(settings, {Py.Repr(value)}) on a stored Map gave {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
            var seen = await Mark();
            Ensure(seen == "list-holds", $"the failed contains(settings, {Py.Repr(value)}) changed mark to {Py.Repr(seen)}");
        }

        await Guarded("NOT contains(settings, :v)", S("theme"), "negated-holds");
        var negated = await Mark();
        Ensure(negated == "negated-holds", $"NOT contains on a stored Map did not apply; mark is {Py.Repr(negated)}");

        await Guarded("contains(settings.theme, :v)", S("ar"), "nested-string-holds");
        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["mark"], S("nested-string-holds")),
            $"contains on the nested String 'dark' with 'ar' did not apply; mark is {Py.Repr(item["mark"])}");
        Ensure(
            Py.Equal(item["settings"], settings),
            $"the Map read back as {Py.Repr(item["settings"])}, expected {Py.Repr(settings)}");
    }
}
