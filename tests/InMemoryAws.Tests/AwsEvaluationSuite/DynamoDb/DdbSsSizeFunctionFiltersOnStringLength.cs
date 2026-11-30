// Translated from behavioral/dynamodb/check_ddb_ss_size_function_filters_on_string_length.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-size-function-filters-on-string-length</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsSizeFunctionFiltersOnStringLength
{
    private const string Check = "ddb-ss-size-function-filters-on-string-length";

    /// <summary>
    /// size(#n) filters on the name attribute's character length, not the attribute value itself.
    /// <c>&gt; 10</c> selects the two longest names and <c>= 8</c> the one eight-character name among seed lengths
    /// 8, 10, 10, 11, 13, so both a strict and an equality boundary are discriminating.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-size-function-filters-on-string-length")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "size");
        foreach (var (op, n) in new[] { (">", 10), ("=", 8) })
        {
            var items = (await ScanAll(ddb, name, r =>
            {
                r.FilterExpression = $"size(#n) {op} :l";
                r.ExpressionAttributeNames = Names(("#n", "name"));
                r.ExpressionAttributeValues = Item((":l", N(n.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            })).Items;
            var expected = IdsWhere(r => op == ">" ? r.Name.Length > n : r.Name.Length == n);
            Ensure(expected.Count > 0, $"seed-derived expectation for size {op} {n} is empty");
            Ensure(
                Ids(items).SequenceEqual(expected),
                $"size(name) {op} {n} returned {ListRepr(Ids(items))}, expected {ListRepr(expected)}");
        }
    }
}
