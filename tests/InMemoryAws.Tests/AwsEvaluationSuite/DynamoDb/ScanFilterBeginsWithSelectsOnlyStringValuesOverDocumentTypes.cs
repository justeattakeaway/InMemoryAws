// Translated from behavioral/dynamodb/check_scan_filter_begins_with_selects_only_string_values_over_document_types.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.scan-filter-begins-with-selects-only-string-values-over-document-types</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScanFilterBeginsWithSelectsOnlyStringValuesOverDocumentTypes
{
    private const string Check = "scan-filter-begins-with-selects-only-string-values-over-document-types";

    /// <summary>
    /// A Scan FilterExpression begins_with keeps only items whose attribute is a String with the
    /// prefix: a Map, List or String Set holding that text is filtered out, NOT keeps exactly those,
    /// and a path into the Map's String member selects it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Scan.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.scan-filter-begins-with-selects-only-string-values-over-document-types")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-scanbw-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        // Each non-string value holds the text "lamp" where a string reading of it would match.
        var rows = Item(
            ("as-string", S("lamp-amber")),
            ("as-map", M(("lamp", S("lamp-amber")))),
            ("as-list", L(S("lamp-amber"))),
            ("as-set", SS("lamp-amber", "lamp-teal")),
            ("other-string", S("lantern-amber")));
        foreach (var (ident, value) in rows)
        {
            await ddb.PutItemAsync(table, Item(("id", S(ident)), ("info", value)));
        }

        // Item ids a strongly consistent Scan with the expression returns, across every page.
        async Task<HashSet<string>> Ids(string expression, Dictionary<string, string> names) =>
            [.. (await SeededTable.ScanAll(ddb, table, request =>
            {
                request.FilterExpression = expression;
                request.ExpressionAttributeNames = names;
                request.ExpressionAttributeValues = Item((":p", S("lamp")));
            })).Items.Select(item => item["id"].S)];

        var names = Names(("#i", "info"));
        var picked = await Ids("begins_with(#i, :p)", names);
        Ensure(picked.SetEquals(["as-string"]), $"begins_with on info selected {Py.Repr(Sorted(picked))}");

        var negated = await Ids("NOT begins_with(#i, :p)", names);
        string[] expectedNot = ["as-map", "as-list", "as-set", "other-string"];
        Ensure(
            negated.SetEquals(expectedNot),
            $"NOT begins_with on info selected {Py.Repr(Sorted(negated))}, expected {Py.Repr(Sorted(expectedNot))}");

        var member = await Ids("begins_with(#i.#k, :p)", Names(("#i", "info"), ("#k", "lamp")));
        Ensure(member.SetEquals(["as-map"]), $"begins_with on the Map's String member selected {Py.Repr(Sorted(member))}");
    }
}
