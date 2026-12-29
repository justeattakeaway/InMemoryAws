// Translated from behavioral/dynamodb/check_update_item_contains_on_nested_map_attribute_fails_while_list_holding_it_applies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Net;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-contains-on-nested-map-attribute-fails-while-list-holding-it-applies</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemContainsOnNestedMapAttributeFailsWhileListHoldingItApplies
{
    private const string Check = "update-item-contains-on-nested-map-attribute-fails-while-list-holding-it-applies";
    private static readonly (string Alias, string Name)[] AllNames = [("#d", "doc"), ("#in", "inner"), ("#sh", "shelf"), ("#t", "tick")];

    /// <summary>
    /// contains() on a nested path holding a Map is accepted but false for the whole map and its key,
    /// so UpdateItem is refused with ConditionalCheckFailedException and writes nothing, while the same
    /// map operand against a nested List that holds it satisfies the condition.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-contains-on-nested-map-attribute-fails-while-list-holding-it-applies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-nmap-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var entry = M(("colour", S("teal")));
        var stored = Item(
            ("id", S("doc-1")),
            ("doc", M(("inner", entry), ("shelf", L(S("spare"), entry)))));
        await ddb.PutItemAsync(table, stored);
        var key = Item(("id", S("doc-1")));

        Task<UpdateItemResponse> Conditional(string path, AttributeValue operand, string tick) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #t = :tick",
            ConditionExpression = $"contains({path}, :probe)",
            ExpressionAttributeNames = Used(path),
            ExpressionAttributeValues = Item((":probe", operand), (":tick", S(tick))),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        });

        foreach (var (label, operand) in new[]
        {
            ("the whole map", entry), ("one of its keys", S("colour")),
            ("one of its values", S("teal")),
        })
        {
            var refusal = await Refusal(
                () => Conditional("#d.#in", operand, label),
                answer => $"the conditional update applied, expected a refusal: {answer}");
            Ensure(
                refusal.CodeAndMessage() == ConditionFailed,
                $"contains(doc.inner, {label}) on a nested Map: expected {Py.Repr(ConditionFailed)}, " +
                $"got {Py.Repr(refusal.CodeAndMessage())}");
            var old = refusal.OldItem();
            Ensure(
                Py.Equal(old, stored),
                $"the refusal for {label} returned {Py.Repr(old)} as the old item, expected {Py.Repr(stored)}");
        }

        var afterRefusals = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(afterRefusals, stored),
            $"refused updates still changed the item: read back {Py.Repr(afterRefusals)}, expected {Py.Repr(stored)}");

        var output = await Conditional("#d.#sh", entry, "list-holds-map");
        Ensure(output.HttpStatusCode == HttpStatusCode.OK, $"control update answered {output.HttpStatusCode}");
        var applied = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(applied.GetValueOrDefault("tick"), S("list-holds-map")),
            $"contains(doc.shelf, map) on a List holding that map did not apply: read back {Py.Repr(applied)}");
        Ensure(
            Py.Equal(applied["doc"], stored["doc"]),
            $"the applied update changed the document it only tested: {Py.Repr(applied["doc"])}");
    }

    private static Dictionary<string, string> Used(string path) =>
        Names([.. AllNames.Where(n => path.Contains(n.Alias, StringComparison.Ordinal) || n.Alias == "#t")]);
}
