// Translated from behavioral/dynamodb/check_update_condition_size_of_nested_and_empty_list.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-condition-size-of-nested-and-empty-list</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateConditionSizeOfNestedAndEmptyList
{
    private const string Check = "update-condition-size-of-nested-and-empty-list";

    private const string Unmet = "The conditional request failed";

    /// <summary>
    /// size() on a List held in a map member counts its elements and on an empty List is 0, so
    /// conditions matching those counts apply the update and an off-by-one count fails it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-condition-size-of-nested-and-empty-list")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-sizelst-");
        var budgetS = BudgetSeconds(ctx);

        await ddb.CreateKeyedTable(table, "cart", Check);
        ctx.OnCleanup(DropTableWithin(ddb, table, budgetS));
        await ddb.UntilActiveWithin(table, budgetS);

        var key = Item(("cart", S("basket-12")));
        var stored = Item(
            ("cart", S("basket-12")),
            ("basket_doc", M(("line_items", L(S("tea"), N("2"), M())))),
            ("coupon_list", L()),
            ("cart_phase", S("open")));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> Guarded(string condition, string lines, string empty) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET cart_phase = :next",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":next", S("checked")), (":lines", N(lines)), (":empty", N(empty))),
        });

        const string condition = "size(basket_doc.line_items) = :lines AND size(coupon_list) = :empty";
        foreach (var (lines, empty) in new[] { ("2", "0"), ("4", "0"), ("3", "1") })
        {
            var got = await RefusedWith(() => Guarded(condition, lines, empty), answer => $"UpdateItem was expected to be refused but returned {answer}");
            Ensure(
                Py.Equal(got, ("ConditionalCheckFailedException", Unmet)),
                $"size(basket_doc.line_items) = {lines} AND size(coupon_list) = {empty} over a 3-element and an " +
                $"empty list answered {Py.Repr(got)}, expected ('ConditionalCheckFailedException', {Py.Repr(Unmet)})");
        }

        var item = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(item, stored), $"item after the unmet conditions is {Py.Repr(item)}, expected {Py.Repr(stored)}");

        await Guarded(condition, "3", "0");
        var final = await ddb.ConsistentItem(table, key);
        var want = new Dictionary<string, AttributeValue>(stored) { ["cart_phase"] = S("checked") };
        Ensure(Py.Equal(final, want), $"item after the matching size() condition is {Py.Repr(final)}, expected cart_phase='checked'");
    }
}
