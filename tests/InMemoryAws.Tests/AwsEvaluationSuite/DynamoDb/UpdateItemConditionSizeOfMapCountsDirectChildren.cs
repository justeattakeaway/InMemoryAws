// Translated from behavioral/dynamodb/check_update_item_condition_size_of_map_counts_direct_children.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-size-of-map-counts-direct-children</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionSizeOfMapCountsDirectChildren
{
    private const string Check = "update-item-condition-size-of-map-counts-direct-children";

    /// <summary>
    /// size() of a Map in an UpdateItem condition is its count of direct children, nested keys not
    /// counted, an empty Map is 0, and the count follows a key added to the stored Map.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-size-of-map-counts-direct-children")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-mapsize-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("doc", S("settings")));
        await ddb.PutItemAsync(table, Item(
            ("doc", S("settings")),
            ("settings", M(
                ("theme", S("dark")),
                ("volume", N("7")),
                ("layout", M(("left", N("1")), ("right", N("2")), ("top", N("3")), ("bottom", N("4")))))),
            ("spare", M()),
            ("stamp", S("initial"))));

        Func<Task<UpdateItemResponse>> Guarded(string condition, int size, string stamp) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET stamp = :stamp",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":n", N(size.ToString(CultureInfo.InvariantCulture))), (":stamp", S(stamp))),
        });

        async Task<string> Stamp() => (await ddb.ConsistentItem(table, key))!["stamp"].S;

        async Task<(string? Code, string? Message)> Failure(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, result => $"the conditional update went through: {result}")).CodeAndMessage();

        // Seven keys in all, three of them direct children of settings.
        var got = await Failure(Guarded("size(settings) = :n", 7, "counted-nested"));
        Ensure(Py.Equal(got, ConditionFailed), $"size(settings) = 7 answered {Py.Repr(got)}");
        var current = await Stamp();
        Ensure(current == "initial", $"a failing size() condition left stamp={Py.Repr(current)}");

        await Guarded("size(settings) = :n", 3, "three-children")();
        current = await Stamp();
        Ensure(current == "three-children", $"size(settings) = 3 left stamp={Py.Repr(current)}");

        await Guarded("size(settings.layout) = :n", 4, "nested-four")();
        current = await Stamp();
        Ensure(current == "nested-four", $"size(settings.layout) = 4 left stamp={Py.Repr(current)}");

        await Guarded("size(spare) = :n", 0, "empty-zero")();
        current = await Stamp();
        Ensure(current == "empty-zero", $"size(spare) = 0 left stamp={Py.Repr(current)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET settings.lang = :v",
            ExpressionAttributeValues = Item((":v", S("en"))),
        });
        got = await Failure(Guarded("size(settings) = :n", 3, "stale-count"));
        Ensure(Py.Equal(got, ConditionFailed), $"size(settings) = 3 after adding a key answered {Py.Repr(got)}");
        current = await Stamp();
        Ensure(current == "empty-zero", $"a failing size() condition left stamp={Py.Repr(current)}");

        await Guarded("size(settings) = :n", 4, "four-children")();
        current = await Stamp();
        Ensure(current == "four-children", $"size(settings) = 4 left stamp={Py.Repr(current)}");
    }
}
