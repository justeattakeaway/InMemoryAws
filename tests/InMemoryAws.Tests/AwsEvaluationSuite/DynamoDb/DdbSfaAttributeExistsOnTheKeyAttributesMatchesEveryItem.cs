// Translated from behavioral/dynamodb/check_ddb_sfa_attribute_exists_on_the_key_attributes_matches_every_item.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-attribute-exists-on-the-key-attributes-matches-every-item</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaAttributeExistsOnTheKeyAttributesMatchesEveryItem
{
    private const string Check = "ddb-sfa-attribute-exists-on-the-key-attributes-matches-every-item";

    /// <summary>
    /// attribute_exists on either key attribute matches all six items; attribute_not_exists on a key matches none.
    /// Key attributes exist on every item by construction, so this is a tautology the evaluator must
    /// still honour, including over the reserved-word sort key <c>timestamp</c>, which must be aliased.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-attribute-exists-on-the-key-attributes-matches-every-item")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "keyexists");
        await Seed(ctx, name);

        var byHash = Ids((await Scan(ddb, name, r => r.FilterExpression = "attribute_exists(id)")).Items);
        var byRange = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "attribute_exists(#t)";
            r.ExpressionAttributeNames = Names(("#t", "timestamp"));
        })).Items);
        var none = await Scan(ddb, name, r => r.FilterExpression = "attribute_not_exists(id)");
        Ensure(byHash.SequenceEqual(All), $"attribute_exists(id) returned {TupleRepr(byHash)}, expected {TupleRepr(All)}");
        Ensure(byRange.SequenceEqual(All), $"attribute_exists(timestamp) returned {TupleRepr(byRange)}, expected {TupleRepr(All)}");
        Ensure(
            none.Items.Count == 0 && none.Scanned == All.Count,
            $"attribute_not_exists(id) returned {TupleRepr(Ids(none.Items))} over {none.Scanned} " +
            $"examined, expected nothing over {All.Count}");
    }
}
