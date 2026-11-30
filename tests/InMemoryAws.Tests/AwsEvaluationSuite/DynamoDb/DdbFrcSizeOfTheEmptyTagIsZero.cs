// Translated from behavioral/dynamodb/check_ddb_frc_size_of_the_empty_tag_is_zero.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-size-of-the-empty-tag-is-zero</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcSizeOfTheEmptyTagIsZero
{
    private const string Check = "ddb-frc-size-of-the-empty-tag-is-zero";

    /// <summary>
    /// size(tag) = 0 selects exactly the items whose tag is the empty string, matching tag = ''.
    /// size() is a separate evaluator path from equality: an emulator that computes it from a NULL
    /// placeholder, or that refuses size() on an empty value, diverges here.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-size-of-the-empty-tag-is-zero")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "size");
        await Seed(ctx, name);
        var zero = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "size(tag) = :z";
            r.ExpressionAttributeValues = Item((":z", N("0")));
        })).Items);
        var eq = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "tag = :e";
            r.ExpressionAttributeValues = Item((":e", S("")));
        })).Items);
        Ensure(zero.SequenceEqual(["item1", "item2"]), $"size(tag) = 0 returned {TupleRepr(zero)}, expected ('item1', 'item2')");
        Ensure(zero.SequenceEqual(eq), $"size(tag) = 0 gave {TupleRepr(zero)} but tag = '' gave {TupleRepr(eq)}");
        var six = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "size(tag) = :n";
            r.ExpressionAttributeValues = Item((":n", N("6")));
        })).Items);
        Ensure(six.SequenceEqual(["item3"]), $"size(tag) = 6 returned {TupleRepr(six)}, expected ('item3',) for 'active'");
    }
}
