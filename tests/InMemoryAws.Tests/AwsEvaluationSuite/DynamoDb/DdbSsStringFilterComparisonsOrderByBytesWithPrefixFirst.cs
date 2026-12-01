// Translated from behavioral/dynamodb/check_ddb_ss_string_filter_comparisons_order_by_bytes_with_prefix_first.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-string-filter-comparisons-order-by-bytes-with-prefix-first</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsStringFilterComparisonsOrderByBytesWithPrefixFirst
{
    private const string Check = "ddb-ss-string-filter-comparisons-order-by-bytes-with-prefix-first";

    /// <summary>
    /// String comparisons in a filter order by UTF-8 bytes: upper case sorts before lower case, and a prefix sorts before its extensions.
    /// So <c>name BETWEEN 'A' AND 'C'</c> excludes 'Charlie Davis' and <c>name &lt; 'a'</c> holds for every capitalised name.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-string-filter-comparisons-order-by-bytes-with-prefix-first")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "ord");
        static string Column(SsRow r, string attr) => attr switch
        {
            "name" => r.Name,
            "email" => r.Email,
            _ => r.Status,
        };
        static int Cmp(string a, string b) => Encoding.UTF8.GetBytes(a).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(b));
        static List<string> Derive(string attr, Func<string, bool> test) => IdsWhere(r => test(Column(r, attr)));

        var cases = new (string Expr, string Attr, (string Key, string Value)[] Vals, List<string> Want)[]
        {
            ("#x BETWEEN :lo AND :hi", "name", [(":lo", "A"), (":hi", "C")], Derive("name", b => Cmp("A", b) <= 0 && Cmp(b, "C") <= 0)),
            ("#x < :lo", "name", [(":lo", "a")], Derive("name", b => Cmp(b, "a") < 0)),
            ("#x >= :lo", "name", [(":lo", "j")], Derive("name", b => Cmp(b, "j") >= 0)),
            ("#x >= :lo", "email", [(":lo", "j")], Derive("email", b => Cmp(b, "j") >= 0)),
            ("#x > :lo", "status", [(":lo", "inactive")], Derive("status", b => Cmp(b, "inactive") > 0)),
        };
        List<int> sizes = [.. cases.Select(c => c.Want.Count)];
        Ensure(sizes.SequenceEqual([2, 5, 0, 2, 2]), $"the seed-derived expectations moved: {Py.Repr(sizes)}");
        foreach (var (expr, attr, vals, want) in cases)
        {
            var got = Ids((await ScanAll(ddb, name, r =>
            {
                r.FilterExpression = expr;
                r.ExpressionAttributeNames = Names(("#x", attr));
                r.ExpressionAttributeValues = vals.ToDictionary(v => v.Key, v => S(v.Value), StringComparer.Ordinal);
            })).Items);
            var valsRepr = "{" + string.Join(", ", vals.Select(v => $"{Py.Repr(v.Key)}: {Py.Repr(v.Value)}")) + "}";
            Ensure(got.SequenceEqual(want), $"{expr} on {attr} with {valsRepr} returned {ListRepr(got)}, expected {ListRepr(want)}");
        }
    }
}
