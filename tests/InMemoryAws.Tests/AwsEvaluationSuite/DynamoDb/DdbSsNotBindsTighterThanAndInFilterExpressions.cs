// Translated from behavioral/dynamodb/check_ddb_ss_not_binds_tighter_than_and_in_filter_expressions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-not-binds-tighter-than-and-in-filter-expressions</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsNotBindsTighterThanAndInFilterExpressions
{
    private const string Check = "ddb-ss-not-binds-tighter-than-and-in-filter-expressions";

    /// <summary>
    /// Unparenthesised <c>NOT #s = :a AND #c = :b</c> filters as <c>(NOT #s = :a) AND #c = :b</c>, not as <c>NOT (... AND ...)</c>.
    /// DynamoDB evaluates NOT before AND, so a status exclusion combined with a category match keeps only the basic, non-active records.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-not-binds-tighter-than-and-in-filter-expressions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "not");
        void Common(ScanRequest r, string filter)
        {
            r.FilterExpression = filter;
            r.ExpressionAttributeNames = Names(("#s", "status"), ("#c", "category"));
            r.ExpressionAttributeValues = Item((":a", S("active")), (":b", S("basic")));
        }

        var tight = IdsWhere(r => r.Status != "active" && r.Category == "basic");
        var loose = IdsWhere(r => !(r.Status == "active" && r.Category == "basic"));
        Ensure(!tight.SequenceEqual(loose), $"the seed cannot tell the two parses apart: both give {ListRepr(tight)}");

        var bare = await ScanAll(ddb, name, r => Common(r, "NOT #s = :a AND #c = :b"));
        Ensure(
            Ids(bare.Items).SequenceEqual(tight),
            $"`NOT #s = :a AND #c = :b` returned {ListRepr(Ids(bare.Items))}, expected {ListRepr(tight)} (NOT binds first); " +
            $"the NOT-over-AND parse would give {ListRepr(loose)}");
        Ensure(
            (bare.Count, bare.Scanned) == (tight.Count, Rows.Count),
            $"the unparenthesised filter reported Count {bare.Count} / ScannedCount {bare.Scanned}, expected " +
            $"{tight.Count} / {Rows.Count}");
        var grouped = await ScanAll(ddb, name, r => Common(r, "NOT (#s = :a AND #c = :b)"));
        Ensure(
            Ids(grouped.Items).SequenceEqual(loose),
            $"`NOT (#s = :a AND #c = :b)` returned {ListRepr(Ids(grouped.Items))}, expected {ListRepr(loose)}");
        var swapped = await ScanAll(ddb, name, r => Common(r, "#c = :b AND NOT #s = :a"));
        Ensure(
            Ids(swapped.Items).SequenceEqual(tight),
            $"`#c = :b AND NOT #s = :a` returned {ListRepr(Ids(swapped.Items))}, expected {ListRepr(tight)}: AND commutes");
    }
}
