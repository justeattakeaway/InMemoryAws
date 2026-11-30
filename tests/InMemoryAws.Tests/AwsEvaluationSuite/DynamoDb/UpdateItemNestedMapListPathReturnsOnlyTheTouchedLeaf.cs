// Translated from behavioral/dynamodb/check_update_item_nested_map_list_path_returns_only_the_touched_leaf.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-nested-map-list-path-returns-only-the-touched-leaf</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemNestedMapListPathReturnsOnlyTheTouchedLeaf
{
    private const string Check = "update-item-nested-map-list-path-returns-only-the-touched-leaf";

    /// <summary>
    /// Arithmetic on a map &gt; list &gt; map path, gated by a sibling leaf, returns in UPDATED_OLD and
    /// UPDATED_NEW only that leaf under its parents, and a nested projection reads back the same
    /// shape while the untouched elements stay as stored; a mismatched sibling leaf refuses it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-nested-map-list-path-returns-only-the-touched-leaf")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, ddb);
        var key = Item(("pk", S("order")));
        var first = M(("qty", N("1")));
        await ddb.PutItemAsync(table, Order(first, M(("qty", N("4")), ("sku", S("k2")))));

        async Task<Dictionary<string, AttributeValue>> Bump(ReturnValue returnValues, string sku = "k2") =>
            (await ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET cart.rowset[1].qty = cart.rowset[1].qty + :step",
                ConditionExpression = "cart.rowset[1].sku = :sku",
                ExpressionAttributeValues = Item((":step", N("1")), (":sku", S(sku))),
                ReturnValues = returnValues,
            })).Attributes;

        static Dictionary<string, AttributeValue> Leaf(string qty) =>
            Item(("cart", M(("rowset", L(M(("qty", N(qty))))))));

        var old = await Bump(ReturnValue.UPDATED_OLD);
        Ensure(Py.Equal(old, Leaf("4")), $"UPDATED_OLD must hold only the touched leaf, as 4; got {Py.Repr(old)}");

        var (refused, error) = await FidelityContext.Capture(() => Bump(ReturnValue.UPDATED_NEW, sku: "k7"));
        if (error is null)
        {
            throw Fail($"a mismatched sibling sku must refuse the update; got {Py.Repr(refused)}");
        }

        var got = error.CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"a mismatched sibling sku must fail the condition: {Py.Repr(got)}");
        var held = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(held, Order(first, M(("qty", N("5")), ("sku", S("k2"))))),
            $"the refused update must leave rowset[1].qty at 5: {Py.Repr(held)}");

        var @new = await Bump(ReturnValue.UPDATED_NEW);
        Ensure(Py.Equal(@new, Leaf("6")), $"UPDATED_NEW must hold only the touched leaf, as 6; got {Py.Repr(@new)}");

        var projected = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = key,
            ConsistentRead = true,
            ProjectionExpression = "cart.rowset[1].qty, cart.label",
        })).Item;
        var want = Item(("cart", M(("rowset", L(M(("qty", N("6"))))), ("label", S("spring")))));
        Ensure(Py.Equal(projected, want), $"the nested projection must keep only the named leaves: {Py.Repr(projected)}");

        var whole = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(whole, Order(first, M(("qty", N("6")), ("sku", S("k2"))))),
            $"only rowset[1].qty may change, from 4 to 6: {Py.Repr(whole)}");
    }

    /// <summary>The check's <c>_make_table</c>: a one-key table, dropped (and waited out) at cleanup.</summary>
    private static async Task<string> MakeTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-deep-path-");
        await ddb.CreateKeyedTable(name, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
        return name;
    }

    /// <summary>The check's <c>_order</c>: the item whose <c>cart.rowset</c> is <paramref name="rowset"/>.</summary>
    private static Dictionary<string, AttributeValue> Order(params AttributeValue[] rowset) =>
        Item(("pk", S("order")), ("cart", M(("rowset", L(rowset)), ("label", S("spring")))));
}
