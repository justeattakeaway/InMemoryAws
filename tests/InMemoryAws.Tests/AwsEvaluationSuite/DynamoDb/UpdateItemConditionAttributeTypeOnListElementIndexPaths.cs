// Translated from behavioral/dynamodb/check_update_item_condition_attribute_type_on_list_element_index_paths.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-attribute-type-on-list-element-index-paths</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionAttributeTypeOnListElementIndexPaths
{
    private const string Check = "update-item-condition-attribute-type-on-list-element-index-paths";

    /// <summary>
    /// attribute_type on a list element path reads that element's own type, through to a map key
    /// inside it; a different type or an index past the end fails the UpdateItem condition.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-attribute-type-on-list-element-index-paths")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-atidx-");
        await ddb.CreateKeyedTable(table, "ref", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("ref", S("kit-22")));
        var stored = Spread(
            key,
            ("parts", L(
                M(("sku", S("bolt-m4")), ("qty", N("12"))),
                S("loose washer"),
                L(N("1"), N("2")),
                NS("5", "8"))),
            ("marks", SS("init")));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> Mark(string path, string typeName, string label) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD #m :label",
            ConditionExpression = $"attribute_type({path}, :t)",
            ExpressionAttributeNames = Names(("#m", "marks"), ("#p", "parts")),
            ExpressionAttributeValues = Item((":label", SS(label)), (":t", S(typeName))),
        });

        foreach (var (path, typeName) in new[]
        {
            ("#p[1]", "M"), ("#p[0]", "L"), ("#p[3]", "SS"), ("#p[4]", "S"),
            ("#p[0].sku", "N"),
        })
        {
            var got = await RefusedWith(
                () => Mark(path, typeName, $"miss-{typeName}"),
                answer => $"the conditional update was applied: {answer}");
            Ensure(
                got == ConditionFailed,
                $"attribute_type({path}, {typeName}) answered {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
        }

        var unchanged = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(CanonicalSets(unchanged), CanonicalSets(stored)),
            $"five refused updates left the item as {Py.Repr(unchanged)}");

        var applied = new HashSet<string>(StringComparer.Ordinal) { "init" };
        foreach (var (path, typeName) in new[]
        {
            ("#p[0]", "M"), ("#p[1]", "S"), ("#p[2]", "L"), ("#p[3]", "NS"),
            ("#p[0].sku", "S"), ("#p[2][1]", "N"),
        })
        {
            var label = $"{path.Replace("#p", "parts", StringComparison.Ordinal)}:{typeName}";
            await Mark(path, typeName, label);
            applied.Add(label);
        }

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            applied.SetEquals(final["marks"].SS),
            $"marks is {Py.Repr(Sorted(final["marks"].SS))}, expected {Py.Repr(Sorted(applied))}");
        Ensure(
            Py.Equal(CanonicalSets(final["parts"]), CanonicalSets(stored["parts"])),
            $"the list changed to {Py.Repr(final["parts"])}");
    }
}
