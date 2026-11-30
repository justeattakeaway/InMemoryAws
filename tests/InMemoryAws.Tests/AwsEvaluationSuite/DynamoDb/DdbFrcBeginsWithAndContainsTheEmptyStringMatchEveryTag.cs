// Translated from behavioral/dynamodb/check_ddb_frc_begins_with_and_contains_the_empty_string_match_every_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-begins-with-and-contains-the-empty-string-match-every-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcBeginsWithAndContainsTheEmptyStringMatchEveryTag
{
    private const string Check = "ddb-frc-begins-with-and-contains-the-empty-string-match-every-tag";

    /// <summary>
    /// begins_with(tag, '') and contains(tag, '') match every string tag, empty or not, while the
    /// non-empty prefix 'act' matches only the 'active' item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-begins-with-and-contains-the-empty-string-match-every-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "bw");
        await Seed(ctx, name);
        var bw = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "begins_with(tag, :e)";
            r.ExpressionAttributeValues = Item((":e", S("")));
        })).Items);
        var ct = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "contains(tag, :e)";
            r.ExpressionAttributeValues = Item((":e", S("")));
        })).Items);
        Ensure(bw.SequenceEqual(All), $"begins_with(tag, '') returned {TupleRepr(bw)}, expected {TupleRepr(All)}");
        Ensure(ct.SequenceEqual(All), $"contains(tag, '') returned {TupleRepr(ct)}, expected {TupleRepr(All)}");
        var act = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "begins_with(tag, :p)";
            r.ExpressionAttributeValues = Item((":p", S("act")));
        })).Items);
        Ensure(act.SequenceEqual(["item3"]), $"begins_with(tag, 'act') returned {TupleRepr(act)}, expected ('item3',)");
    }
}
