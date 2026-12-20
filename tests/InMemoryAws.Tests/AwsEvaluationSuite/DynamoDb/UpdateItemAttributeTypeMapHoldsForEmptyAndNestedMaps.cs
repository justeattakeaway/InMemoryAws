// Translated from behavioral/dynamodb/check_update_item_attribute_type_map_holds_for_empty_and_nested_maps.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-map-holds-for-empty-and-nested-maps</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeMapHoldsForEmptyAndNestedMaps
{
    private const string Check = "update-item-attribute-type-map-holds-for-empty-and-nested-maps";

    /// <summary>
    /// attribute_type(path, M) holds for an empty map and for a map reached by a nested path, so
    /// the guarded UpdateItem writes; the same guard on a string inside the map fails unchanged.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-map-holds-for-empty-and-nested-maps")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-atm-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, BudgetSeconds(ctx), status => $"table {Py.Repr(table)} still {Py.Repr(status)} when the wait ran out");

        var key = Item(("pk", S("doc-1")));
        await ddb.PutItemAsync(table, Item(
            ("pk", S("doc-1")),
            ("blank", M()),
            ("m_out", M(("m_in", M(("txt_1", S("kept")))))),
            ("hits", N("0"))));

        Task<UpdateItemResponse> Bump(string condition, string typeName) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = hits + :one",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":one", N("1")), (":t", S(typeName))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var first = await Bump("attribute_type(blank, :t)", "M");
        Ensure(Py.Equal(first.Attributes, Item(("hits", N("1")))), $"guard on the empty map returned {Py.Repr(first.Attributes)}, expected hits 1");

        var second = await Bump("attribute_type(m_out.m_in, :t)", "M");
        Ensure(Py.Equal(second.Attributes, Item(("hits", N("2")))), $"guard on the nested map returned {Py.Repr(second.Attributes)}, expected hits 2");

        var got = await RefusedWith(() => Bump("attribute_type(m_out.m_in.txt_1, :t)", "M"), answer => $"the call was expected to be refused but returned {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_type M on a string inside the map answered {Py.Repr(got)}");

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(stored["hits"], N("2")), $"hits is {Py.Repr(stored["hits"])} after two guarded writes and one refused write");
        Ensure(Py.Equal(stored["blank"], M()), $"the empty map was stored back as {Py.Repr(stored["blank"])}");
        Ensure(
            Py.Equal(stored["m_out"], M(("m_in", M(("txt_1", S("kept")))))),
            $"the nested map changed to {Py.Repr(stored["m_out"])}");
    }
}
