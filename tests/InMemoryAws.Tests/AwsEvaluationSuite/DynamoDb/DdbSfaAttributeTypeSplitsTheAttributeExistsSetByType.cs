// Translated from behavioral/dynamodb/check_ddb_sfa_attribute_type_splits_the_attribute_exists_set_by_type.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-attribute-type-splits-the-attribute-exists-set-by-type</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaAttributeTypeSplitsTheAttributeExistsSetByType
{
    private const string Check = "ddb-sfa-attribute-type-splits-the-attribute-exists-set-by-type";

    /// <summary>
    /// attribute_type(#a, S) and attribute_type(#a, N) split a mixed-type attribute's exists set exactly.
    /// A sparse attribute in a schemaless table can hold a different type on each item; the type
    /// function must read the stored type tag, not infer it from the value or from another item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-attribute-type-splits-the-attribute-exists-set-by-type")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "type");
        await Seed(ctx, name);
        // A seventh item, distinct in type from the six below: status stored as the number 1.
        await ddb.PutItemAsync(name, Item(("id", S("user-006")), ("timestamp", N("1700000008")), (Attr, N("1"))));

        async Task<List<string>> Typed(string t) => Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "attribute_type(#a, :t)";
            r.ExpressionAttributeNames = Names(("#a", Attr));
            r.ExpressionAttributeValues = Item((":t", S(t)));
        })).Items);

        var have = Ids((await ScanExists(ddb, name)).Items);
        var (strings, numbers) = (await Typed("S"), await Typed("N"));
        List<string> wantHave = [.. With.Append("user-006").Order(StringComparer.Ordinal)];
        Ensure(have.SequenceEqual(wantHave), $"attribute_exists returned {TupleRepr(have)}, expected {TupleRepr(wantHave)}");
        Ensure(strings.SequenceEqual(With), $"attribute_type S returned {TupleRepr(strings)}, expected {TupleRepr(With)}");
        Ensure(numbers.SequenceEqual(["user-006"]), $"attribute_type N returned {TupleRepr(numbers)}, expected ('user-006',)");
        Ensure(
            strings.Concat(numbers).Order(StringComparer.Ordinal).SequenceEqual(have),
            $"the S slice {TupleRepr(strings)} and the N slice {TupleRepr(numbers)} do not reassemble {TupleRepr(have)}");
    }
}
