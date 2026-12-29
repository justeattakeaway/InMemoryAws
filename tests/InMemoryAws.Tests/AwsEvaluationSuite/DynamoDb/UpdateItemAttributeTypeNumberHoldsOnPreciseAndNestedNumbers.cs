// Translated from behavioral/dynamodb/check_update_item_attribute_type_number_holds_on_precise_and_nested_numbers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-number-holds-on-precise-and-nested-numbers</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeNumberHoldsOnPreciseAndNestedNumbers
{
    private const string Check = "update-item-attribute-type-number-holds-on-precise-and-nested-numbers";

    // 38 significant digits, the most a DynamoDB number keeps.
    private const string Wide = "12345678901234567890123456789012345678";
    private const string WidePlusOne = "12345678901234567890123456789012345679";

    /// <summary>
    /// attribute_type(path, N) holds on a 38-digit number, a map member and a list element, so a
    /// guarded ADD keeps full precision; on a numeric-looking String or a number set it is false.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-number-holds-on-precise-and-nested-numbers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-atnum-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("meter")));
        await ddb.PutItemAsync(table, Spread(
            key,
            ("wide", N(Wide)),
            ("gauge", M(("lvl", N("-0.5")))),
            ("samples", L(N("7"), S("x"))),
            ("code", S("7")),
            ("lots", NS("1", "2"))));

        var applied = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD wide :one",
            ConditionExpression =
                "attribute_type(wide, :t) AND attribute_type(gauge.lvl, :t) " +
                "AND attribute_type(samples[0], :t)",
            ExpressionAttributeValues = Item((":one", N("1")), (":t", S("N"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(applied.Attributes, Item(("wide", N(WidePlusOne)))),
            $"the N-guarded ADD returned {Py.Repr(applied.Attributes)}, expected {Py.Repr(WidePlusOne)}");

        foreach (var path in new[] { "code", "lots", "samples", "samples[1]", "gauge" })
        {
            var got = await RefusedWith(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = "ADD wide :one",
                    ConditionExpression = $"attribute_type({path}, :t)",
                    ExpressionAttributeValues = Item((":one", N("1")), (":t", S("N"))),
                }),
                answer => $"the update was expected to be refused but was applied: {answer}");
            Ensure(got == ConditionFailed, $"attribute_type({path}, N) on a non-number answered {Py.Repr(got)}");
        }

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final["wide"], N(WidePlusOne)),
            $"only the guarded ADD should have applied; wide is {Py.Repr(final["wide"])}");
        Ensure(
            Py.Equal(final["code"], S("7")) && Sorted(final["lots"].NS).SequenceEqual(["1", "2"]),
            $"the non-number attributes changed: code={Py.Repr(final["code"])} lots={Py.Repr(final["lots"])}");
    }
}
