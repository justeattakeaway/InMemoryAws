// Translated from behavioral/dynamodb/check_ddb_ss_string_functions_are_case_sensitive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-string-functions-are-case-sensitive</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsStringFunctionsAreCaseSensitive
{
    private const string Check = "ddb-ss-string-functions-are-case-sensitive";

    /// <summary>
    /// begins_with and contains compare strings byte-for-byte, not case-folded: an upper-case name
    /// prefix matches, its lower-case spelling matches nothing, and contains finds a substring anywhere.
    /// An emulator that case-folds values, or implements contains as begins_with, changes these result sets.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-string-functions-are-case-sensitive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "str");
        async Task<List<string>> IdsOf(string expr, string attr, string value) =>
            Ids((await ScanAll(ddb, name, r =>
            {
                r.FilterExpression = expr;
                r.ExpressionAttributeNames = Names(("#a", attr));
                r.ExpressionAttributeValues = Item((":v", S(value)));
            })).Items);

        var cases = new (string Expr, string Attr, string Value, List<string> Expected)[]
        {
            ("begins_with(#a, :v)", "name", "J", IdsWhere(r => r.Name.StartsWith('J'))),
            ("begins_with(#a, :v)", "name", "j", []),
            ("begins_with(#a, :v)", "email", "j", IdsWhere(r => r.Email.StartsWith('j'))),
            ("contains(#a, :v)", "name", "o", IdsWhere(r => r.Name.Contains('o', StringComparison.Ordinal))),
        };
        Ensure(
            cases.Select(c => c.Expected.Count).SequenceEqual([2, 0, 2, 3]),
            $"seed-derived expectations moved: {Py.Repr(cases.Select(c => c.Expected).ToList())}");
        foreach (var (expr, attr, value, expected) in cases)
        {
            var got = await IdsOf(expr, attr, value);
            Ensure(got.SequenceEqual(expected), $"{expr} on {attr} with {Py.Repr(value)} returned {ListRepr(got)}, expected {ListRepr(expected)}");
        }
    }
}
