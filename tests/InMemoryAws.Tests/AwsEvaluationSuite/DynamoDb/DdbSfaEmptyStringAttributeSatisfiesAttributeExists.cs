// Translated from behavioral/dynamodb/check_ddb_sfa_empty_string_attribute_satisfies_attribute_exists.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-empty-string-attribute-satisfies-attribute-exists</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaEmptyStringAttributeSatisfiesAttributeExists
{
    private const string Check = "ddb-sfa-empty-string-attribute-satisfies-attribute-exists";

    /// <summary>
    /// A non-key attribute stored as the empty string exists: attribute_exists matches it and
    /// size() reports 0. Empty strings are legal for non-key attributes, so a store that treats ""
    /// as falsy -- or drops it on write -- would silently move the item to the not-exists set.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-empty-string-attribute-satisfies-attribute-exists")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "empty");
        await Seed(ctx, name);
        Dictionary<string, AttributeValue> Key() => Item(("id", S("user-005")), ("timestamp", N("1700000007")));
        Dictionary<string, AttributeValue> Emptied() => Item(("id", S("user-005")), ("timestamp", N("1700000007")), (Attr, S("")));
        await ddb.PutItemAsync(name, Emptied());

        var stored = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Key(), ConsistentRead = true })).Item;
        Ensure(Py.Equal(stored, Emptied()), $"GetItem returned {Py.Repr(stored)}, expected status ''");
        var have = Ids((await ScanExists(ddb, name)).Items);
        List<string> wantHave = [.. With.Append("user-005").Order(StringComparer.Ordinal)];
        Ensure(
            have.SequenceEqual(wantHave),
            $"attribute_exists returned {TupleRepr(have)}; an empty-string attribute exists, so user-005 " +
            $"belongs beside {TupleRepr(With)}");
        var zero = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "size(#a) = :z";
            r.ExpressionAttributeNames = Names(("#a", Attr));
            r.ExpressionAttributeValues = Item((":z", N("0")));
        })).Items);
        Ensure(zero.SequenceEqual(["user-005"]), $"size(status) = 0 returned {TupleRepr(zero)}, expected ('user-005',)");
    }
}
