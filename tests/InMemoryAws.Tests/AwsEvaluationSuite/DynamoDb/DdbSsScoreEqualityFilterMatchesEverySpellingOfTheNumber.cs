// Translated from behavioral/dynamodb/check_ddb_ss_score_equality_filter_matches_every_spelling_of_the_number.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-score-equality-filter-matches-every-spelling-of-the-number</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsScoreEqualityFilterMatchesEverySpellingOfTheNumber
{
    private const string Check = "ddb-ss-score-equality-filter-matches-every-spelling-of-the-number";

    /// <summary>
    /// <c>score = :v</c> and <c>score IN (...)</c> match a stored N score however the operand spells it (95.0, 095, 9.5E1).
    /// N is a decimal, not a string, and a score written as 78.000 reads back as 78.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-score-equality-filter-matches-every-spelling-of-the-number")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "spl");
        async Task<List<string>> IdsOf(string filter, Dictionary<string, AttributeValue> values) =>
            Ids((await ScanAll(ddb, name, r =>
            {
                r.FilterExpression = filter;
                r.ExpressionAttributeValues = values;
            })).Items);

        var top = IdsWhere(r => r.Score == "95");
        foreach (var spelling in new[] { "95", "95.0", "095", "9.5E1", "95.000" })
        {
            var got = await IdsOf("score = :v", Item((":v", N(spelling))));
            Ensure(
                got.SequenceEqual(top),
                $"`score = {spelling}` returned {ListRepr(got)}, expected {ListRepr(top)}: every spelling of 95 " +
                "is the same number");
        }

        var pair = IdsWhere(r => r.Score is "92" or "45");
        var inPair = await IdsOf("score IN (:x, :y)", Item((":x", N("92.00")), (":y", N("4.5e1"))));
        Ensure(inPair.SequenceEqual(pair), $"`score IN (92.00, 4.5e1)` returned {ListRepr(inPair)}, expected {ListRepr(pair)}");
        var none = await IdsOf("score = :v", Item((":v", N("9.5"))));
        Ensure(none.Count == 0, $"`score = 9.5` returned {ListRepr(none)}, expected no record");

        var row = Rows.First(r => r.Id == "user-003");
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = KeyOf(row),
            UpdateExpression = "SET score = :v",
            ExpressionAttributeValues = Item((":v", N("78.000"))),
        });
        var score = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = KeyOf(row), ConsistentRead = true })).Item["score"];
        Ensure(Py.Equal(score, N("78")), $"a score written as 78.000 reads back as {Py.Repr(score)}, expected {{'N': '78'}}");
    }
}
