// Translated from behavioral/dynamodb/check_ddb_sfa_null_typed_attribute_satisfies_attribute_exists.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-null-typed-attribute-satisfies-attribute-exists</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaNullTypedAttributeSatisfiesAttributeExists
{
    private const string Check = "ddb-sfa-null-typed-attribute-satisfies-attribute-exists";

    /// <summary>
    /// An attribute stored as NULL exists: attribute_exists returns it with the string-valued items,
    /// attribute_type NULL and = NULL select only it, and attribute_not_exists returns only the items without it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-null-typed-attribute-satisfies-attribute-exists")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "null");
        await Seed(ctx, name);
        var extra = Item(("id", S("user-004")), ("timestamp", N("1700000006")), (Attr, Null()));
        await ddb.PutItemAsync(new PutItemRequest { TableName = name, Item = extra });

        async Task<List<string>> IdsOf(string filter, Dictionary<string, AttributeValue>? values = null) =>
            Ids((await Scan(ddb, name, r =>
            {
                r.FilterExpression = filter;
                r.ExpressionAttributeNames = Names(("#a", Attr));
                r.ExpressionAttributeValues = values;
            })).Items);

        var have = await IdsOf("attribute_exists(#a)");
        List<string> want = [.. With.Append("user-004").Order(StringComparer.Ordinal)];
        Ensure(
            have.SequenceEqual(want),
            $"attribute_exists returned {TupleRepr(have)}; a NULL-typed attribute exists, so user-004 belongs " +
            $"beside {TupleRepr(With)}");
        var typed = await IdsOf("attribute_type(#a, :t)", Item((":t", S("NULL"))));
        Ensure(typed.SequenceEqual(["user-004"]), $"attribute_type NULL returned {TupleRepr(typed)}, expected ('user-004',)");
        var equalNull = await IdsOf("#a = :n", Item((":n", Null())));
        Ensure(equalNull.SequenceEqual(["user-004"]), $"#a = NULL returned {TupleRepr(equalNull)}, expected ('user-004',)");
        var lack = await IdsOf("attribute_not_exists(#a)");
        Ensure(lack.SequenceEqual(Without), $"attribute_not_exists returned {TupleRepr(lack)}, expected {TupleRepr(Without)}");
    }
}
