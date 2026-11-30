// Translated from behavioral/dynamodb/check_ddb_frc_empty_string_nested_in_a_list_or_map_matches_only_by_document_path.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-empty-string-nested-in-a-list-or-map-matches-only-by-document-path</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcEmptyStringNestedInAListOrMapMatchesOnlyByDocumentPath
{
    private const string Check = "ddb-frc-empty-string-nested-in-a-list-or-map-matches-only-by-document-path";

    private static Dictionary<string, AttributeValue>[] Nested() =>
    [
        Item(("id", S("list")), ("tag", L(S(""), S("x"))), ("ResolvedAt", N("5"))),
        Item(("id", S("map")), ("tag", M(("inner", S("")))), ("ResolvedAt", N("5"))),
        Item(("id", S("set")), ("tag", SS("")), ("ResolvedAt", N("5"))),
    ];

    /// <summary>
    /// An empty string inside an L, M or SS tag never equals '', but tag[0], tag.inner and contains() reach it.
    /// Equality is type-strict, so the empty-tag count stays 2; a filter on a nested empty value must name its document path.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-empty-string-nested-in-a-list-or-map-matches-only-by-document-path")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "nest");
        await Seed(ctx, name);
        await Seed(ctx, name, Nested());
        foreach (var item in Nested())
        {
            var got = (await ddb.GetItemAsync(new GetItemRequest
            {
                TableName = name,
                Key = Item(("id", item["id"])),
                ConsistentRead = true,
            })).Item;
            Ensure(Py.Equal(got, item), $"GetItem {Py.Repr(item["id"].S)} returned {Py.Repr(got)}, expected {Py.Repr(item)}");
        }

        var every = SeedItems().Concat(Nested()).ToList();
        var live = every.Where(i => decimal.Parse(i["ResolvedAt"].N, CultureInfo.InvariantCulture) > 0).ToList();

        static bool HoldsEmpty(AttributeValue tag)
        {
            if (tag.S is not null)
            {
                return true; // every string contains the empty substring
            }

            if (tag.SS is not null)
            {
                return tag.SS.Contains("");
            }

            if (tag.L is not null)
            {
                return tag.L.Any(e => Py.Equal(e, S("")));
            }

            return false;
        }

        List<string> IdsWhere(Func<AttributeValue, bool> test) =>
            [.. live.Where(i => test(i["tag"])).Select(i => i["id"].S).Order(StringComparer.Ordinal)];

        var want = new Dictionary<string, List<string>>(StringComparer.Ordinal)
        {
            ["equality"] = [.. Match],
            ["list-element"] = IdsWhere(t => t.L is not null && Py.Equal(t.L[0], S(""))),
            ["map-member"] = IdsWhere(t => t.M is not null && t.M.TryGetValue("inner", out var inner) && Py.Equal(inner, S(""))),
            ["contains"] = IdsWhere(HoldsEmpty),
        };
        var names = Names(("#t", "tag"), ("#i", "inner"));
        var filters = new (string Label, string Expr, Dictionary<string, string> Names)[]
        {
            ("equality", "#t = :empty_tag AND ResolvedAt > :zero", Names(("#t", "tag"))),
            ("list-element", "#t[0] = :empty_tag AND ResolvedAt > :zero", Names(("#t", "tag"))),
            ("map-member", "#t.#i = :empty_tag AND ResolvedAt > :zero", names),
            ("contains", "contains(#t, :empty_tag) AND ResolvedAt > :zero", Names(("#t", "tag"))),
        };
        var gotSets = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (label, expr, attrNames) in filters)
        {
            var res = await Scan(ddb, name, r =>
            {
                r.FilterExpression = expr;
                r.ExpressionAttributeNames = attrNames;
                r.ExpressionAttributeValues = Values();
            });
            gotSets[label] = Ids(res.Items);
            Ensure(res.Scanned == every.Count, $"the {label} filter examined {res.Scanned} items, expected {every.Count}");
        }

        Ensure(
            want.Keys.All(k => gotSets[k].SequenceEqual(want[k])),
            $"the filters selected {SetsRepr(gotSets)}, expected {SetsRepr(want)}");
    }

    private static string SetsRepr(Dictionary<string, List<string>> sets) =>
        "{" + string.Join(", ", sets.Select(e => $"{Py.Repr(e.Key)}: {TupleRepr(e.Value)}")) + "}";
}
