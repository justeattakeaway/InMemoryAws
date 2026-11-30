// Translated from behavioral/dynamodb/check_ddb_frc_empty_string_equality_partitions_the_table.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-empty-string-equality-partitions-the-table</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcEmptyStringEqualityPartitionsTheTable
{
    private const string Check = "ddb-frc-empty-string-equality-partitions-the-table";

    /// <summary>
    /// tag = '' and tag &lt;&gt; '' split the three items 2/1 with no overlap, and IN with '' agrees with =.
    /// The partition property (disjoint, covering) is what makes this discriminating against a stub
    /// that treats the empty string as absent, or returns everything regardless of the filter.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-empty-string-equality-partitions-the-table")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "eq");
        await Seed(ctx, name);
        var eq = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "tag = :e";
            r.ExpressionAttributeValues = Item((":e", S("")));
        })).Items);
        var ne = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "tag <> :e";
            r.ExpressionAttributeValues = Item((":e", S("")));
        })).Items);
        var inn = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "tag IN (:e, :x)";
            r.ExpressionAttributeValues = Item((":e", S("")), (":x", S("absent-value")));
        })).Items);
        List<string> wantEq = [.. SeedItems().Where(i => i["tag"].S.Length == 0).Select(i => i["id"].S).Order(StringComparer.Ordinal)];
        Ensure(
            eq.SequenceEqual(wantEq) && wantEq.SequenceEqual(["item1", "item2"]),
            $"tag = '' returned {TupleRepr(eq)}, expected {TupleRepr(wantEq)}");
        Ensure(ne.SequenceEqual(["item3"]), $"tag <> '' returned {TupleRepr(ne)}, expected ('item3',)");
        Ensure(!eq.Intersect(ne).Any(), "= and <> overlapped");
        List<string> union = [.. eq.Concat(ne).Order(StringComparer.Ordinal)];
        Ensure(union.SequenceEqual(All), $"= and <> together cover {Py.Repr(union)}, expected {TupleRepr(All)}");
        Ensure(inn.SequenceEqual(wantEq), $"tag IN ('', 'absent-value') returned {TupleRepr(inn)}, expected {TupleRepr(wantEq)}");
    }
}
